# Subviora Data Protection — KMS and deployment

## Architecture
ASP.NET Core Identity's bearer token protection uses a shared key ring in PostgreSQL
(`DataProtectionKeys`). The master-key XML element is encrypted before being written.
A fresh AES-256 data key obtained from AWS KMS is used with AES-GCM; the wrapped data key,
nonce, authentication tag and ciphertext are persisted, not the plaintext data key.
KMS calls use the ECS task role through the SDK's normal credential chain.
The KMS key ARN is configuration, not a credential.

## Before merging
1. Create a symmetric customer-managed KMS key in the service region with automatic rotation enabled.
2. Allow the ECS **task role** to use `kms:GenerateDataKey` and `kms:Decrypt` on that key.
   The execution role and GitHub OIDC role do not need these cryptographic permissions.
   AWS KMS must be reachable from the task network (public route/NAT or interface VPC endpoint).
3. Create a GitHub Actions repository **variable** named `DATA_PROTECTION_KMS_KEY_ARN` whose
   value is the full key ARN (not the alias). The deploy workflow validates it and
   injects it as `DataProtection__KmsKeyArn` with `DataProtection__RequireKms=true`.
4. Run the backend CI tests or run locally from the repository root:
   ```powershell
   dotnet test backend/SubTrack.Api.Tests/SubTrack.Api.Tests.csproj --configuration Release
   ```
   The tests use a fake KMS and require no AWS credentials.
5. Check the PR and merge only when CI is green and the production KMS configuration is ready.

## Deployment and validation
The existing one-off ECS migration task applies the additive migration, validates the KMS
encrypt/decrypt path, and initializes/verifies the persisted key ring before the service is
updated. If the task exits non-zero, the workflow does not roll out the new service revision.
The API checks the configuration and key ring again at startup. It refuses to start with
unencrypted existing keys or missing production KMS configuration. Do not delete keys to
work around these errors.

After deployment, check CloudWatch for:
`KMS-backed Data Protection startup check passed.`

Check the database without returning raw key XML:
```sql
SELECT COUNT(*) AS total_keys,
       COUNT(*) FILTER (WHERE "Xml" LIKE '%<kmsEnvelope%') AS kms_encrypted_keys
FROM "DataProtectionKeys";
```
Both counts should be nonzero and equal. Then sign in, record whether an authenticated endpoint
returns 200, force a new ECS deployment using the same task definition, wait for stability
and repeat the request using the same token. The token must still be within its normal lifetime.

Existing tokens from the old, non-shared key ring may need one-time reauthentication at cutover.

## Local development
Use a separate development database. Without KMS configuration, the local key ring is
persisted but its master-key XML is not encrypted by KMS. Never copy it into production.
For local Docker/API runs, explicitly set `ASPNETCORE_ENVIRONMENT=Development` (and
`DOTNET_ENVIRONMENT=Development` if that variable is set/used). For EF commands,
keep the existing development database connection configuration.

## Rotation and rollback
AWS automatic rotation retains the same KMS key ARN and continues decrypting older ciphertext;
no application deployment is needed for automatic rotation. Do not disable or schedule deletion
of this KMS key while data, backups or active tokens rely on it. Replacing the ARN with a different
KMS key is a separate, planned migration. Preserve the PostgreSQL key ring and its backups
during rollback; do not run the Down migration just to roll back application code.
