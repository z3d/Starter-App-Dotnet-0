# DAST failed now and then on a card number that was a problem response's trace id

- **Found:** 2026-11-29
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

The scheduled DAST of two products built from this template, one on 29 November and one on 30 November, each failed on one High PII Disclosure (rule 10062): `6720278998544` and `507186533828`, both in 405 problem responses to the scan's wrong-method probes. Each was a digit run inside the problem's `traceId`, which is random hex: a scan sends thousands of error requests, and now and then one id's digits run 12 or more long and pass the Luhn check. The first product's rerun passed.

## What was wrong

The gate counted every instance of every alert, and ZAP cannot filter on where in a body its evidence sits. The plan's JSON report is now traditional-json-plus, which carries each instance's response body, and `dast/lib/gate.jq` drops a rule 10062 instance whose evidence appears in the body's top-level `traceId` and nowhere else in it. The rule still runs on every response, and the same digits in any other field, or in a body that is not a JSON object, still fail the run. `dast/tests/run-tests.sh` covers both sides; the next scheduled scans are the check against ZAP's real report.
