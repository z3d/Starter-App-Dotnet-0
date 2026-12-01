# The DAST gate's definition of a finding. run-dast.sh and dast/tests/run-tests.sh both include it.
#
# A problem response carries a traceId of random hex. Now and then its digits run 12 or more long and
# pass the Luhn check, and PII Disclosure (rule 10062) reads a card number in them. Such an instance is
# no disclosure when its evidence appears in the response body's top-level traceId and nowhere else in
# the body; the same digits anywhere else still count, as does any body that is not a JSON object.
# The response body is in the report because the plan's JSON report uses traditional-json-plus.
def trace_id_only:
  (.evidence // "") as $e
  | ((."response-body" // "") | (try fromjson catch null)) as $body
  | ($e != "")
    and (($body | type) == "object")
    and (($body.traceId | type) == "string")
    and ($body.traceId | contains($e))
    and (($body | del(.traceId) | tojson) | contains($e) | not);

# The instances that count: all of them, less rule 10062's traceId-only ones.
def finding_instances:
  if .pluginid == "10062" then [(.instances // [])[] | select(trace_id_only | not)]
  else (.instances // []) end;

# An alert suppressed by an alertFilter (newRisk "False Positive") keeps its riskcode but gets confidence
# "0"; a real finding carries at least one instance that counts.
def real: .confidence != "0" and (finding_instances | length) > 0;
