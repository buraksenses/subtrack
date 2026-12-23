# Session security: foundation (phase 1 of 2)

This additive migration establishes the PostgreSQL-backed session store. No HTTP endpoint, ASP.NET Identity bearer scheme, mobile application, access-token expiry or existing token behavior changes in this PR. The new store is not yet registered/used by live routes. Do not claim that production refresh replay is mitigated until phase 2 disables the legacy issuing/refresh paths and validates a session on every authenticated request.

## Data model

- auth_sessions: ID, user ID, captured Identity security stamp, creation, absolute expiry, revocation.
- session_refresh_tokens: token ID, session ID, SHA-256 of a random 256-bit opaque secret (64 uppercase hex characters), creation, used timestamp. Raw token returned only after commit and never stored. The unique hash detects lookup collisions; a partial unique index enforces one unused token per session. Deleting a user cascades to sessions and refresh-token rows.
- Initial policy: seven-day absolute lifetime, no expiry extension on rotation. No access-token issuance in this phase. Used token hashes must be retained at least through absolute session expiry to detect replay; expired-family cleanup/retention policy is a phase-2 operational task.

## Concurrency / transaction

A PostgreSQL READ COMMITTED transaction locks the session row with SELECT FOR UPDATE, re-reads the old token and security stamp under lock, conditionally marks the old token used, inserts a replacement, commits. Revocation takes the same session row lock. Replay of a previously used token revokes the entire affected session; other sessions are untouched. An unknown/expired token is invalid, not proof of replay. A failed replacement insert rolls consumption back. In-flight protected operations cannot be retroactively undone. Two concurrent refresh requests for the same token trigger strict reuse detection, even if both were legitimate, so the mobile must single-flight refresh (and not retry a failed refresh blindly). A lost response after commit can require re-login.

## Test / rollout

Backend CI runs the PostgreSQL 17 integration tests in a dedicated disposable database. A model/snapshot consistency test runs even without a database. For local tests from the repository root using Windows CMD and your existing local Compose database:

    docker compose up -d db
    docker compose exec db createdb -U subtrack subtrack_session_tests
    set "SUBTRACK_SESSION_TEST_DB=Host=127.0.0.1;Port=5432;Database=subtrack_session_tests;Username=subtrack;Password=local-development-only"
    dotnet test backend/SubTrack.Api.Tests/SubTrack.Api.Tests.csproj -c Release

For PowerShell set `$env:SUBTRACK_SESSION_TEST_DB = "Host=127.0.0.1;Port=5432;Database=subtrack_session_tests;Username=subtrack;Password=local-development-only"` instead. If the database already exists, do not recreate it. Tests use migrations, separate contexts, simulated insert failure, concurrent rotation, family revocation and security stamp invalidation. They insert disposable users exclusively into the named local test DB; never point them at production. Without the variable the DB integration tests are explicitly skipped.

Require successful CI and schema-model match before merging; normal deployment runs the additive migration. If reverting application code, leave the new unused tables in place; don't drop tables in a shared database to roll back. Validate normal production login/subscriptions/health afterwards.

## Phase 2 (not part of this PR)

Wire compatible login/register/refresh/logout endpoints without a legacy bypass, enforce session-aware bearer authentication, define credential change and all-device revocation semantics, migrate clients with a coordinated rollout, handle 401/429 and refresh single-flight, use secure device storage if persistence is required, establish token retention and security telemetry. Decide whether to adopt a dedicated OpenID Connect provider rather than extend the first-party application flow.
