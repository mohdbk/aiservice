# Changelog

Every release of HRMS and the Careers Portal, newest first. Versions follow [Semantic Versioning](https://semver.org):
**major** when the servers need work to update (settings, database steps), **minor** for new features, **patch**
for fixes. Write each change under "Unreleased" as it is merged; `scripts/release.py` turns it into the next
version's notes.

## Unreleased

## 1.0.0 (2026-12-01)

First versioned release.

- **Careers Portal:** jobs in Arabic and English, sign-up starting from a CV (details filled in from it), saved CVs,
  job alerts, applications with suggested answers to the job's questions, assessments and the Big Five
  questionnaire, account page with data download and deletion. UAE Design System, right to left first.
- **HRMS:** jobs with structured requirements and role profiles, AI CV scoring against the approved requirements,
  personality fit against the role profile, talent pool, interviews, offers, approvals, requisitions, letters as PDF,
  reports, system health and audit.
- **HRMS assistant:** answers and proposes changes (each needs an Approve click), schedules interviews.
- **Deployment:** two Docker images (HRMS, Careers Portal) on Linux, versioned and published by GitLab CI;
  `/healthz` on each shows the running version.
