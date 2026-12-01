# On-Premises Deployment Guide

**Ministry of Economy & Tourism: HRMS (Human Resources Management System) and Careers Portal**

This guide covers moving the system from the Railway demo to ministry **Linux servers with Docker**. Nothing in the
production setup depends on Railway or on any outside service: the model, email, virus scanning and backups all point
at ministry systems.

---

## 1. What you are deploying

Two apps, each one ASP.NET Core (.NET 10) container image, plus SQL Server and the ministry's own services:

| App | Image | Folders | What is in it | Who reaches it |
|---|---|---|---|---|
| **HRMS** | `hrms` | `backend` (with the assistant in `backend/src/Moet.Hrms.Agent`), `hrms/web` | The staff app (React), the API on SQL Server (portal API, staff API, background jobs for emails, scoring, reminders and backups, PDF letters with Chromium and the Noto fonts) and the HRMS assistant, in one app | Staff only (internal network or VPN) |
| **Careers portal** | `portal` | `portal/host`, `portal/web` | The candidate site (React) and its small server, the only part that calls the API, with a service key | Internet (DMZ) |
| **SQL Server** | | | 2019 or later, licensed edition. HRMS creates and updates the schema itself on start | No |
| **Model server** | | | Any OpenAI-compatible endpoint (vLLM recommended), in-country or on-prem | No |
| **ClamAV** | `clamav/clamav` | | Virus scanning of every upload (in the compose file) | Recommended |
| **OCR service** | | | Optional (`OCR_URL`): reads scanned and photographed CVs. Without it, the AI model reads them from the page images if it accepts images (`LLM_VISION_MODEL`, or the main model; `CV_READ_WITH_MODEL=0` turns this off) | Optional |

```
Staff browser ──HTTPS──► reverse proxy ──► hrms container (staff app + API + assistant) ──► SQL Server
                                                     └──► model server, SMTP relay, ClamAV, OCR, backup store
Candidate browser ──HTTPS──► DMZ proxy / WAF ──► portal container ──service key──► hrms container /api/portal
```

The staff app and its API share one address, so the staff sign-in cookie stays `SameSite=Strict` and the API's
same-origin check holds. The assistant runs inside the HRMS container on its loopback address only, and its tools
call the API in memory as the signed-in staff member. The portal's server calls the API with
`Authorization: token <key>:<secret>`; candidates' browsers never reach the API. Both containers are stateless:
files, keys and sessions are in SQL Server, so a container can be replaced at any time.

---

## 2. Versions and releases

Each release has a version number (`VERSION` in the repository, `CHANGELOG.md` for what changed) and two images
tagged with it in the GitLab container registry of this project:

```
<registry>/hrms:1.4.2      <registry>/portal:1.4.2      (also 1.4 and latest)
```

- **major** (2.0.0): the servers need work to update: read the release notes first (new settings, a database step).
- **minor** (1.5.0): new features; update by changing the version.
- **patch** (1.4.3): fixes only.

Each container's `/healthz` answers `{"ok":true,"version":"1.4.2","commit":"..."}`, and the HRMS menu shows the
version at the bottom, so it is always clear what is running.

**Making a release** (on an up-to-date `main`, after writing the changes under "Unreleased" in `CHANGELOG.md`):

```bash
python3 scripts/release.py minor --push     # or patch, major, or a version such as 1.5.0
```

It sets the version everywhere, commits, tags `v1.5.0` and pushes. The GitLab pipeline for the tag runs the checks
and tests, builds both images, pushes them to the registry and creates the GitLab release with the notes. Pushes
to `main` also build images tagged `main` for a test server.

---

## 3. Linux server and Docker

### 3.1 Server prerequisites

| Item | Notes |
|---|---|
| Linux server | Any current distribution with Docker Engine 24 or later and the Compose plugin. 4 vCPU and 8 GB RAM for both apps (HRMS uses Chromium for letters); more for many staff |
| Registry access | The server pulls from the GitLab registry: `docker login <registry>` once with a deploy token (GitLab: Settings > Repository > Deploy tokens, scope `read_registry`) |
| Reverse proxy | nginx, HAProxy or the ministry's load balancer, with the TLS certificates, in front of each app |
| SQL Server | Reachable from the server on 1433 |

The images carry everything they need (Chromium for PDF letters, fonts); the server needs no other internet access.

### 3.2 Placement

- **Two servers (recommended):** HRMS on an internal server, the portal on a DMZ server. Run only the `hrms` and
  `clamav` services on the first (`docker compose up -d hrms clamav`) and only `portal` on the second, with
  `HRMS_API_URL` set to the HRMS internal HTTPS address. The firewall allows only the DMZ server to reach it.
- **One server:** both apps on one internal server, with only the portal published to the internet through the
  reverse proxy or WAF. The compose file connects the portal to HRMS on the internal Docker network.

To keep the portal's path to the portal API only, set on HRMS `PORTAL_ONLY_PORTS` (ports where only `/api/portal` and
`/healthz` answer; publish one such port to the DMZ server) and `PORTAL_API_ALLOWED_IPS` (the portal server's
address or range).

### 3.3 Install

```bash
mkdir -p /opt/moet-hrms && cd /opt/moet-hrms
# copy deploy/docker-compose.yml and deploy/.env.example from the release into this folder
cp .env.example .env && chmod 600 .env && vi .env
docker login <registry>
docker compose pull
docker compose up -d
docker compose ps                      # both "healthy" after the first start
curl -s localhost:8080/healthz         # HRMS: {"ok":true,"version":"1.0.0",...}
curl -s localhost:8081/healthz         # portal
```

Settings in `.env`:

- `IMAGE_REGISTRY` and `HRMS_VERSION`: which release to run.
- The HRMS `PORTAL_API_KEY` and `PORTAL_API_SECRET` are also the portal's key (the compose file passes them to both).
- `AGENT_KEY` (16 characters or more) protects the assistant and encrypts secrets saved in the database (such as
  model keys saved in Setup). Choose it once; changing it later makes those saved secrets unreadable.
- Generate keys with `openssl rand -hex 32`. Keep `.env` readable by root only, or move the values to the
  ministry's secrets store.

The first start creates the database tables and can take a few minutes (the health check allows 5).

For a test server with its own SQL Server: set `SQL_SA_PASSWORD`, point `DB_CONNECTION` at `Server=sqlserver`, and
start with `docker compose --profile with-db up -d`.

### 3.4 SQL Server

- Create the database (for example `MoetHrms`) and give the HRMS login **db_owner** on it: the app runs the schema
  scripts in `backend/src/Moet.Hrms.Infrastructure/Persistence/Schema` on every start, in order, each once.
- Use a SQL login in `DB_CONNECTION` (`User Id=...;Password=...`), `Encrypt=True` and a trusted certificate on SQL
  Server (`TrustServerCertificate=True` only for testing).
- The first administrator comes from `ADMIN_EMAIL` and `ADMIN_PASSWORD` (12 characters or more) on the first start.
  Remove `ADMIN_PASSWORD` from `.env` afterwards and run `docker compose up -d`.

### 3.5 Update

```bash
cd /opt/moet-hrms
# back up the database first: HRMS updates the tables when it starts
sed -i 's/^HRMS_VERSION=.*/HRMS_VERSION=1.5.0/' .env
docker compose pull && docker compose up -d
curl -s localhost:8080/healthz         # shows 1.5.0
```

Read the release notes (GitLab: Deploy > Releases, or `CHANGELOG.md`) before a **major** update. To go back,
restore the database backup and set the previous version.

### 3.6 Reverse proxy

- Forward HTTPS to `HRMS_PORT` (staff) and `PORTAL_PORT` (candidates). Both containers trust `X-Forwarded-For` and
  `X-Forwarded-Proto` (`TRUST_PROXY=1`); on the portal, set `CLIENT_IP_HEADER` if the proxy uses another header (for
  example `x-real-ip`), or `CLIENT_IP_FROM=last` when it appends to `X-Forwarded-For`.
- Turn off response buffering for HRMS `/api/backoffice/agent/run` (nginx: `proxy_buffering off;`) so the assistant's streamed answers
  are not held back.
- Allow uploads up to 50 MB on HRMS and 32 MB on the portal (nginx: `client_max_body_size`).

### 3.7 Logs and troubleshooting

- `docker compose logs -f hrms` (or `portal`); logs rotate at 5 x 20 MB per container.
- With `OTEL_EXPORTER_OTLP_ENDPOINT` set, HRMS sends traces, metrics and logs to the ministry's OpenTelemetry
  collector. **System Health** in HRMS shows the database, email, scanner, model, assistant and backups.

| Symptom | Cause and fix |
|---|---|
| `pull access denied` | `docker login <registry>` with a deploy token, and check `IMAGE_REGISTRY` |
| HRMS restarts on start | Usually `DB_CONNECTION` or SQL permissions: `docker compose logs hrms` |
| Portal exits on start | A portal setting is missing: `SESSION_SECRET` under 32 characters, or the key or secret empty |
| Staff sign-in does nothing | The sign-in cookie needs HTTPS in front (or `COOKIE_SECURE=0` for a first test over HTTP) |
| The portal says the service is unavailable | It cannot reach `HRMS_API_URL`, or its key and secret differ from HRMS |
| HTTP 413 on uploads | The reverse proxy's body size limit (section 3.6) |

---

## 4. Building the images by hand

GitLab CI builds and publishes the images (section 2). To build one elsewhere, from the repository root:

```bash
docker build -f deploy/hrms.Dockerfile --build-arg APP_VERSION=$(cat VERSION) --build-arg GIT_COMMIT=$(git rev-parse HEAD) -t hrms .
docker build --build-arg APP_VERSION=$(cat VERSION) --build-arg GIT_COMMIT=$(git rev-parse HEAD) -t portal portal
```

---

## 5. Settings

Every setting, by part, is in `docs/SERVICES.md`. The ones needed to start:

| Part | Settings |
|---|---|
| HRMS (API and assistant) | `DB_CONNECTION`, `PORTAL_API_KEY`, `PORTAL_API_SECRET`, `PORTAL_URL`, `HRMS_URL`, `ADMIN_EMAIL`, `ADMIN_PASSWORD` (first start), `AGENT_KEY`, `LLM_BASE_URL`, `LLM_MODEL`, `LLM_API_KEY`, `SMTP_*`, `TIME_ZONE` |
| Careers portal | `HRMS_API_URL`, `CAREERS_PORTAL_API_KEY`, `CAREERS_PORTAL_API_SECRET`, `SESSION_SECRET` |

### Careers portal settings

| Setting | Default | Meaning |
|---|---|---|
| `HRMS_API_URL` | | The API, as the portal server reaches it |
| `CAREERS_PORTAL_API_KEY`, `CAREERS_PORTAL_API_SECRET` | | The API's `PORTAL_API_KEY` and `PORTAL_API_SECRET` |
| `SESSION_SECRET` | | 32 characters or more; signs the candidate's session cookie |
| `SESSION_HOURS` | 8 | Candidate session length |
| `COOKIE_SECURE` | 1 | Session cookie only over HTTPS (and HSTS sent) |
| `PORT` | 8080 | Port to listen on in the container |
| `TRUST_PROXY` | 0 | Take the client address from a proxy header (a load balancer or WAF in front) |
| `CLIENT_IP_HEADER` | `x-forwarded-for` | That header |
| `CLIENT_IP_FROM` | `first` | `last` when the proxy in front appends the address it saw |
| `MAX_BODY_MB` | 30 | Largest request (CVs are sent as JSON) |
| `API_TIMEOUT_MS` | 30000 | Time allowed for an API call |
| `WEB_DIST` | `wwwroot` | The built candidate app |

---

## 6. The model

- Any OpenAI-compatible `/v1/chat/completions` endpoint with **tool calling** (the assistant) and **JSON schema or JSON
  mode** (CV scoring and drafts). With vLLM, turn tool calling on (`--enable-auto-tool-choice --tool-call-parser
  <parser for your model>`).
- Set `LLM_BASE_URL`, `LLM_MODEL` and `LLM_API_KEY` on HRMS. The assistant uses the same model unless it has its
  own (`AGENT_LLM_BASE_URL`, `AGENT_LLM_MODEL`, `AGENT_LLM_API_KEY`), and its settings can also be changed in the
  HRMS under **Setup > Assistant Settings**. `LLM_SCORE_MODEL` scores CVs with a different
  (stronger) model; `CV_SCORE_TWICE=1` scores each CV twice and asks for a person when the two disagree.
- A context of 32k tokens or more is enough. Sizing guide for a 27B dense model: one 80 GB GPU (FP16/BF16), or one
  48 GB GPU with FP8 or AWQ quantisation; expect about 5 to 15 seconds per CV.
- CVs are redacted of name, contacts, nationality, age, gender and religion before they are sent, but they are still
  personal data: keep the model in-country or on-prem.
- Token use is recorded for every call (**Assistant Usage**); `LLM_PRICE_INPUT` and `LLM_PRICE_OUTPUT` add a cost
  estimate.

---

## 7. Network and security checklist

- [ ] **Inbound from the internet:** HTTPS to the careers portal only, through the reverse proxy or WAF.
- [ ] **Staff:** HTTPS to HRMS from the ministry network or VPN only.
- [ ] **DMZ to internal:** the portal server to the HRMS portal-only port (`PORTAL_ONLY_PORTS`) only. Nothing else.
- [ ] **HRMS outbound:** SQL Server (1433), the model server, the SMTP relay, ClamAV (3310), the OCR service and
      the backup store, if used.
- [ ] TLS certificates on the two public sites; HSTS is sent by both.
- [ ] `.env` readable by root only (`chmod 600`). No secrets in source control.
- [ ] First administrator's password changed after the first sign-in, and `ADMIN_PASSWORD` removed from the settings.
- [ ] **Assistant permissions:** its tools act as the signed-in staff member with that person's role. Every change it
      proposes needs an **Approve** click by the same person; admin tools are hidden by role and checked again by
      the API.
- [ ] **Audit:** staff actions and assistant turns are in the audit log in HRMS.
- [ ] **AI governance:** scores are recommendations; people make every decision. Each job's requirements (Essential
      and Desirable) are approved by HR before scoring. Staff can correct a requirement's score with a reason; the
      correction is kept and **Hiring Report** shows how often staff and scores agree.
- [ ] ClamAV signatures updated from an internal mirror; `CLAMAV_REQUIRED=1` once the scanner is dependable.

---

## 8. Backups and monitoring

- **SQL Server:** the ministry's usual full and log backups of the database, with a restore tested quarterly. Files
  (CVs, letters, attachments) are stored in the database, so this covers them.
- **Built-in backups:** the API can also export the data to any S3-compatible store (MinIO on-prem) every
  `BACKUP_INTERVAL_HOURS` and keep `BACKUP_KEEP` copies (`BACKUP_S3_*` settings). By default an empty database is
  refilled from the newest export when the API starts (`BACKUP_RESTORE_ON_EMPTY`), which suits the demo; in
  production set `BACKUP_RESTORE_ON_EMPTY=0` and restore deliberately, and use a bucket of its own.
- **Monitoring:** System Health in HRMS, the container logs, OpenTelemetry where set up,
  and the model server's latency.

---

## 9. Before going live

1. **Legal review.** UAE PDPL (Federal Decree-Law 45 of 2021) gives people the right to information about how their
   data is processed and to object to decisions made by automated processing alone. Hiring decisions here are
   always made by people. The portal shows no privacy notice, so ask the legal and data protection team to confirm
   this, or add a notice page in `portal/web`.
2. **Email.** Point `SMTP_*` at the ministry relay and set `PORTAL_URL` and `HRMS_URL`, so activation, password
   reset, interview and staff emails go out with the right links.
3. **Fonts.** Both apps bundle their fonts; no font is fetched from the internet.
4. **UAE PASS** is not wired in yet. It would be added to the portal server as an OpenID Connect sign-in; email
   accounts stay for applicants abroad.
5. **Evaluation.** Score a sample of real, anonymised CVs per job family and compare with HR's own review before
   relying on the scores; the live CV evaluations (`backend/tests/.../CvLiveEvals.cs`) include a fairness check.

---

## 10. Migrating from the Railway demo

The demo holds fictional data only. Start the on-prem system with an empty database: the API creates the schema and
the first administrator, and staff create jobs and settings in HRMS. Do not copy demo applicants, and do not
point `BACKUP_S3_*` at the demo's bucket: an empty database would be refilled from it.

---

## 11. House style

- No em dashes anywhere: not in the apps' text, the model's answers (removed before they are saved or shown) or this
  repository. CI checks it.
- English headings, page names, field labels, navigation, buttons and status labels use **Title Case** ("Create Your
  Account", "Country of Residence"). Body text, hints and notices use sentence case.
- Arabic is the default language. Email, phone and password fields stay left to right in Arabic pages.
- Candidate-facing text never mentions AI, a privacy notice or who reviews applications.
- Icons are **Phosphor** (`@phosphor-icons/react`, regular weight), the UAE Design System icon set. Arrows and carets
  are mirrored in right-to-left pages.
- Components come from the UAE Design System. The ministry logo follows the reading direction, as AEGOV places it (on the right in Arabic pages).
- The maker is the Ministry of Economy & Tourism.
