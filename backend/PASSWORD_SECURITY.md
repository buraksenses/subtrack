# Password hashing hardening

Subviora uses ASP.NET Core Identity's built-in versioned PasswordHasher, not custom hashing.
The policy changes PBKDF2's iteration count from the framework default of 100,000 to 220,000
(the OWASP PBKDF2-HMAC-SHA512 work-factor recommendation). Per-password salt generation and
verification remain framework-managed. No database migration is required.

## Before merging

Run the isolated backend tests from the repository root:

```powershell
dotnet test backend/SubTrack.Api.Tests/SubTrack.Api.Tests.csproj --configuration Release
```

Measure the password verification work factor locally (no AWS or database connection needed):

```powershell
dotnet test backend/SubTrack.Api.Tests/SubTrack.Api.Tests.csproj --configuration Release --filter FullyQualifiedName~ReportsPasswordVerificationCost --logger "console;verbosity=detailed"
```

This is a small diagnostic sample, not a load test or production latency/SLO guarantee.
Assess both the extra CPU cost and production capacity before rollout. A password verified
at the legacy work factor may also require a new hash on its first successful login.

## Local end-to-end rehash

Use a separate local development database containing a test user registered before the change.
Rebuild only the API, retaining the PostgreSQL volume:

```powershell
docker compose up -d --build api
docker compose logs --tail=40 api
```

Do not use `docker compose down -v` as it deletes the database volume.
Compose explicitly sets ASPNETCORE_ENVIRONMENT=Development so local tests do not need KMS.

Inspect the IdentityV3 header without returning actual hashes:

```sql
WITH hashes AS (
    SELECT "Email", decode("PasswordHash", 'base64') AS h
    FROM "AspNetUsers"
    WHERE "PasswordHash" IS NOT NULL
)
SELECT "Email",
       get_byte(h, 5) * 16777216 +
       get_byte(h, 6) * 65536 +
       get_byte(h, 7) * 256 +
       get_byte(h, 8) AS iterations
FROM hashes
WHERE get_byte(h, 0) = 1;
```

Log into `http://localhost:8080/api/auth/login` using an existing local test account
with a 100,000-iteration hash. Verify 200 OK, then rerun the query. The user's hash should
now have 220,000 iterations; accounts that have not logged in should remain at 100,000.
Verify a newly registered local test account starts at 220,000 iterations.
An incorrect password must not succeed or trigger a rehash.
Never run publication or debugging steps with real user passwords or password hashes.

## Production

Deploy only after tests and local rehash succeed. Keep existing hashes; Identity upgrades them
lazily on successful password verification, without asking all users to reset passwords.
Observe login latency and CPU usage after rollout; the first successful login of a legacy user
can be more expensive. This PR does not implement rate limiting, account lockout tuning or
refresh-token changes; those are separate controls.

References:
- https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html
- https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.identity.passwordhasheroptions.iterationcount
