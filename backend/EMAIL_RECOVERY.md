# Email verification and password reset

The API uses ASP.NET Core Identity's Data Protection token providers (30-minute lifetime), the existing KMS-protected shared key ring, and SES v2 with ECS task-role credentials. Verification and reset codes are delivered by email, entered in the app, and submitted in a JSON POST body (not a URL). Never log request bodies, codes, or authorization headers. Password reset changes the password hash and security stamp in one Identity update; access and refresh sessions under the previous stamp are invalid immediately. Confirming email also changes the stamp transactionally.

## Before enabling

1. In Amazon SES, region eu-central-1, create/verify a sender identity (your actual address or domain). For a domain, add the DKIM DNS records and wait for verification.
2. In the SES sandbox, verify a recipient you own for smoke testing. Request production access for transactional mail before onboarding arbitrary recipients.
3. Give the **ECS application task role**, not the execution role, permission to call `ses:SendEmail` on the exact verified sender identity ARN; optionally restrict the `ses:FromAddress` condition to the configured sender. Do not create static AWS access keys. Ensure tasks can reach the SES HTTPS API.
4. In the task definition, configure `EmailRecovery__Region=eu-central-1` and `EmailRecovery__FromAddress=<verified address>`. Keep `EmailRecovery__Enabled=false` until mail delivery, the mobile build, and the existing-user transition are ready. Enable it with `EmailRecovery__Enabled=true`. For enabling in an existing environment, stop/drain old tasks before running the enabled revision so a mixed rollout cannot accept unconfirmed sessions.
5. Existing unconfirmed users must verify their actual email via the app's resend screen. Do not mark them verified in SQL. Demo/fake accounts cannot verify their addresses. Their existing session tokens stop working when confirmation is required. Be aware that existing unverified accounts were not proof of mailbox ownership; review them before public rollout.

No database migration is needed. Disabled mode preserves previous login/registration behavior and returns 503 from all recovery endpoints, never a fake send success. When enabled, unknown-account resend/forgot and known-account requests return the same status/body (not a guarantee of identical timing). SES failures are logged generically and users can request another code. This implementation awaits email delivery with a bounded timeout; it does not have a durable delivery queue. Existing AuthProtection IP/task limits apply; add shared per-recipient quotas and delivery monitoring before high-volume use. Email changes are not supported; the old GET confirmation and framework recovery operations are suppressed.

## Smoke test (own test mailbox only)

- Register: POST /api/auth/register `{"email":"<test email>","password":"<strong password>"}` returns requiresEmailConfirmation=true. Login before verification returns 401. Copy the code from the message (do not share it in chat/logs).
- POST /api/auth/confirmEmail `{"email":"<test email>","code":"<received code>"}` returns 204. Login succeeds.
- Log in twice, then POST /api/auth/forgotPassword `{"email":"<test email>"}` (200).
- POST /api/auth/resetPassword `{"email":"<test email>","resetCode":"<received code>","newPassword":"<new strong password>"}` (204).
- Old access/refresh tokens and old password must fail. The new password must work. Reusing the reset code returns 400. Unknown-account requests must not expose account existence in the response.
- Check app verification/resend and password reset navigation on a phone. Inspect SES delivery metrics separately, without exposing codes.

CI uses a fake email sender and real local PostgreSQL/HTTP; no real mail is sent by automated tests.
