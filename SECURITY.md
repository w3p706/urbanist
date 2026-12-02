# Security Policy

## Reporting a Vulnerability

If you discover a security vulnerability in **Urbanist**, please **do not** open a public GitHub issue.

Instead, report it privately via **GitHub Security Advisories** (*Security → Advisories → Report a vulnerability* in this repository) and include:
- A description of the vulnerability and its potential impact
- Steps to reproduce or a minimal proof of concept
- Any suggested fix or mitigation (optional)

We will acknowledge receipt and aim to respond promptly with an assessment and remediation plan.

## Production Deployment Hardening

When self-hosting Urbanist in production (`docker-compose.yml` + `docker-compose.prod.yml`):
1. Always set strong, randomly generated values for `POSTGRES_PASSWORD`, `JWT_SECRET` (at least 32 random bytes, e.g. `openssl rand -base64 48`), and `ADMIN_PASSWORD` in `.env`.
2. Never run production containers with `ASPNETCORE_ENVIRONMENT=Development` (which enables demo accounts and relaxes secret checks).
3. Always terminate TLS/HTTPS at a reverse proxy in front of `frontend` and configure `PUBLIC_ORIGIN` to the exact HTTPS origin.
4. Keep `.env` out of version control and restrict its filesystem permissions (`chmod 600 .env`).
