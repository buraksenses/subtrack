# December 2026 dependency security hotfix

## Scope
Upgrade the affected Microsoft .NET 10 packages to 10.0.16, align EF Core design tooling,
and use the 10.0.16 ASP.NET runtime in the container. Npgsql and application-level
password/security policy changes are outside the scope of this hotfix.
The CI and deployment workflows verify the container runtime before publishing.
NuGet Audit includes direct and transitive dependencies and fails on reported vulnerabilities
or an unavailable audit feed. Do not suppress the warnings merely to pass CI.

Advisories:
- https://github.com/advisories/GHSA-9mv3-2cwr-p262
- https://github.com/advisories/GHSA-47j5-f64q-w7xc
- https://github.com/advisories/GHSA-fq9x-gv3c-8fxr
- https://github.com/advisories/GHSA-23rf-6693-g89p
- https://github.com/dotnet/core/blob/main/release-notes/10.0/10.0.16/10.0.16.md

## Before rollout
Inspect the currently running ECS task's .NET and ASP.NET shared framework versions (not
the Dockerfile tag alone); determine whether a package-local DataProtection assembly was
loaded. The critical CVE-2026-40372 advisory describes unaffected shared-framework
configurations. An audit warning alone is not proof the deployed binary was vulnerable or
that the service was exploited. Document the result before changing the running task.

## Validation
Run:
```powershell
dotnet restore backend/SubTrack.Api.Tests/SubTrack.Api.Tests.csproj --force-evaluate
dotnet test backend/SubTrack.Api.Tests/SubTrack.Api.Tests.csproj --configuration Release --no-restore
dotnet list backend/SubTrack.Api/SubTrack.Api.csproj package --vulnerable --include-transitive
dotnet list backend/SubTrack.Api.Tests/SubTrack.Api.Tests.csproj package --vulnerable --include-transitive
```

Check the patched image, deployment migration/KMS logs, health, login and authenticated
endpoint. No schema change is planned. Do not roll back to an affected build if an
unrelated problem occurs; fix forward with patched dependencies.

If the old production deployment was affected, follow the official advisory's incident
guidance: after deploying the fix, revoke affected ASP.NET Data Protection keys using the
key manager in a controlled maintenance step, audit durable credentials/capabilities issued
in the exposure window and investigate relevant logs. Revocation invalidates sessions;
coordinate and communicate it explicitly. Do not delete database records or the KMS key.
KMS automatic rotation does not revoke ASP.NET Data Protection tokens.

## Future patches
Review current .NET servicing releases and dependencies regularly, updating the runtime
tag and both CI runtime checks together. The 10.0.16 checks are explicit for this hotfix;
a successful build is not a substitute for auditing new advisories.
