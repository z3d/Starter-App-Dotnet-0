# The payload capture test failed about once in 500 runs, when its random email held a card-like run of digits

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

`PayloadCaptureIntegrationTests.CreateCustomer_ShouldArchiveInboundAndOutboundPayloadsWithSameCorrelationId` failed on CI for main at `c6ba6e3` (run 46614871136, attempt 1; the rerun passed) and once in 15 runs alone on a Mac: `Assert.Contains() Failure: Sub-string not found` at the check that the archive's inbound line holds the request's email.

## What was wrong

The email was `integration-<a random GUID's 32 hex digits>@example.com`. On CI the GUID was `6a1a36c553e143d28968616271041c04`, whose run `28968616271041` is 14 digits and passes the Luhn check, so `PayloadSecretMasker` replaced it as a card number and the archived email no longer matched. The masker is right; the test made an input that is a card number about once in 500 runs (measured over 200,000 random GUIDs). With that GUID fixed in place the test failed three runs in three. The test now maps the GUID's digits to the letters g to p, so the email can hold no digit run, and the class passed ten runs in ten. The local failure's GUID was cut short in the output, so its cause is the same by its shape, not confirmed. The other tests in the class carry their GUIDs only in headers and blob names, which the masker never reads.
