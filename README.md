# MoET HRMS and Careers Portal

**Ministry of Economy & Tourism.** A careers portal for candidates and an HRMS for staff, with AI CV
screening against structured requirements, assessments (including the Big Five questionnaire), interviews, offers and
a HRMS assistant. Arabic first, on the UAE Design System.

## Repository layout

| Path | What |
|---|---|
| `backend/` | **HRMS app**: the .NET 10 API on SQL Server (portal API, staff API, background jobs, PDF letters) with the HRMS assistant inside it (`src/Moet.Hrms.Agent`) |
| `hrms/web/` | The staff app (React), served by HRMS app from `wwwroot` |
| `portal/web/` | The candidate site (React) |
| `portal/host/` | The candidate site's small .NET server: serves the site and calls the API with a service key |
| `portal/server/` | Design preview only: the earlier Node server with mock data, used for screenshots and local design work. Not deployed |
| `deploy/` | Docker: the HRMS image (`hrms.Dockerfile`), `docker-compose.yml` and `.env.example` for the Linux servers |
| `scripts/release.py` | Makes a release: version, changelog, tag |
| `e2e/` | Browser tests, design audit and the walkthrough film |
| `docs/ON_PREM.md` | **On-premises deployment guide** (Docker on Linux, versions, settings, security) |
| `CHANGELOG.md` | What changed in each version |
| `docs/SERVICES.md` | Services and every setting |

## How it works

```
Staff browser ──► HRMS site (staff app + API + assistant) ──► SQL Server, model server, email, virus scanner
Candidate browser ──► Careers portal site (DMZ) ──service key──► HRMS site /api/portal
```

- The model is any OpenAI-compatible endpoint (vLLM on-prem). CVs are redacted before they are sent.
- Scores are recommendations: HR approves each job's requirements and people make every decision.
- The assistant can only propose changes; each one needs an Approve click by the same person.

## Deploying

- **Linux servers (Docker):** two images, `hrms` and `portal`, published to the GitLab container registry for each
  release. `deploy/docker-compose.yml` runs them; `docs/ON_PREM.md` section 3.
- **Versions:** `VERSION` holds the current version and `CHANGELOG.md` what changed. A release is one command,
  `python3 scripts/release.py patch|minor|major --push`; the GitLab pipeline then builds, tests and publishes the
  images and the release notes (`docs/ON_PREM.md` section 2). Updating a server is changing `HRMS_VERSION` and
  `docker compose pull && docker compose up -d`.
- **Demo:** Railway deploys `main` from GitHub: the same two apps, SQL Server and the Demo Seed job.
