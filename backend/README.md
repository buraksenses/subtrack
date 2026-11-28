# SubTrack API

Local demo: from repository root run `docker compose up --build -d`.
Health: http://localhost:8080/health

Register: POST /api/auth/register with email and password.
Login: POST /api/auth/login with email and password (returns accessToken and refreshToken).
Use Authorization: Bearer <accessToken> for /api/subscriptions (GET, POST, PUT /{id}, DELETE /{id}) and DELETE /api/account.
Refresh: POST /api/auth/refresh with refreshToken.
Identity uses opaque bearer tokens, not JWT. No email delivery is configured.
Subscription payload: {"name":"Netflix","amount":299.99,"billingCycle":"monthly","nextPaymentDate":"2026-12-15"}.

Compose is local only. Before production: replace EnsureCreated with reviewed EF migrations, configure durable protected Data Protection keys, HTTPS ingress, secret management, rate limits, email delivery and account recovery. Do not use the local password in production.
