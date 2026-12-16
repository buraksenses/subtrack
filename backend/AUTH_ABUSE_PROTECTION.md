# Authentication abuse protection

## Threat model and initial settings

- Password hashing protects stored credentials, not API availability.
- Built-in ASP.NET Core Identity login calls PasswordSignInAsync with lockoutOnFailure: true. This PR makes the existing account policy explicit: five failures, five-minute lockout, enabled for new accounts. Existing account-specific LockoutEnabled settings are preserved. Counters and lockout end are stored by Identity in PostgreSQL; successful authentication resets failed attempts according to Identity behavior. No database migration.
- Auth endpoints (the /api/auth route group, including register/login/refresh/password recovery) have a fixed window of 20 requests per client IP per minute and 120 requests total per task per minute, plus four concurrent requests per task. Queues are disabled. Rejection is HTTP 429 with Retry-After when the limiter provides it. Fixed windows permit boundary bursts; the concurrency limit is additional protection.
- Health and subscription endpoints are not covered by this auth-specific limiter. Limits are per task and reset after task replacement; they are not distributed. Separate IPs or NAT sharing can affect fairness. IPv6 addresses use /64 buckets, mapped IPv4 addresses normalize to IPv4. The aggregate cap can also temporarily reject legitimate requests during abuse. Monitor CPU, auth latency, 429 frequency and 401 frequency; tune with real traffic. AWS WAF and a distributed store are follow-ups, not part of this PR.
- An attacker can intentionally lock out a known account; do not permanently lock accounts after a fixed count. Built-in Identity still has its own error response behavior; this change does not eliminate all account-discovery signals.

## Production trust boundary

Confirmed ALB X-Forwarded-For mode **Append**. ALB SG subtrack-alb-sg is the sole ingress source for TCP 8080 on subtrack-api-sg (verify that ECS uses only the intended SGs and ALB SG is dedicated to the ALB). ALB subnets: 172.31.16.0/20, 172.31.32.0/20. CI injects these via AuthProtection__TrustedProxyNetworks; review deployment workflow before changing network mapping.
Forwarded headers middleware processes one hop only, from explicitly configured source CIDRs, before routing and limiting. Unconfigured production startup fails; local direct connections ignore forwarded headers. Do not enable automatic unrestricted ASPNETCORE_FORWARDEDHEADERS_ENABLED. CIDR trust is safe only with the SG boundary, not by itself.
No IAM, VPC, WAF, Redis or additional AWS service is created.

## Local verification (PowerShell, disposable test account only)

git fetch origin
git switch feature/auth-abuse-protection
dotnet test backend/SubTrack.Api.Tests/SubTrack.Api.Tests.csproj -c Release
docker compose up -d --build

1. Register a disposable user on localhost:8080/api/auth/register. Confirm it can log in before testing lockout.
2. Make five sequential wrong-password attempts to /api/auth/login. Verify the next correct-password attempt is denied; Identity returns 401 for failed or locked login. Do not repeatedly test a real production account.
3. Read only the disposable user's AccessFailedCount, LockoutEnabled and LockoutEnd in AspNetUsers. Depending on Identity behavior, the count resets when the threshold is reached; LockoutEnd is the authoritative marker. Wait five minutes, then log in successfully.
4. After the window resets, send 21 sequential requests to /api/auth/login (use a non-existent test email so no real account gets locked). Expect up to 20 normal responses and then 429; if other auth calls already consumed budget, 429 can occur sooner. Wait a minute to recover. Verify /health remains 200.
5. Repeat with arbitrary X-Forwarded-For values from local direct connections: they must not create new limiter buckets.
6. CI unit tests cover trust, limiter isolation, aggregate cap, concurrency, IP normalization and configured Identity options. End-to-end login/lockout and actual HTTP 429 are separate manual checks.

## Production rollout

Only merge after CI and local checks pass. Confirm ECS deployment stable, then normal login, bearer-protected GET /api/subscriptions and /health; do not load test production or intentionally lock real users. Monitor CloudWatch ECS CPUUtilization and ALB TargetResponseTime; target 4xx metrics do not isolate 429. For HTTP status breakdown use appropriate application telemetry/ALB access logs if configured. The new policy does not provision logs or alarms. Rollback to previous image removes rate limits but does not erase existing Identity lockouts.
