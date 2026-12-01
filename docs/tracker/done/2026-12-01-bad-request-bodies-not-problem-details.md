# Four 400 responses sent a bare JSON string instead of a problem

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

`GET /api/v1/orders/status/{status}` with an unknown status, and `PUT /api/v1/orders/{id}`, `/customers/{id}` and `/products/{id}` with an id in the URL that differs from the body's, answered 400 with a JSON string as the body and `application/json` as its type. Each endpoint declares `ProducesProblem(400)`, so the OpenAPI document, and the DAST scan and generated client that read it, promised `application/problem+json`.

## What was wrong

The endpoints returned `Results.BadRequest("...")`. `UseStatusCodePages` writes a problem only for an error response with no body, so a result that carries its own body skips it. The four now return `Results.Problem(detail: ..., statusCode: 400)`. `ErrorBodyConventionTests.ErrorResults_CarryNoBodyOfTheirOwn` fails on any `BadRequest`, `NotFound`, `Conflict` or `UnprocessableEntity` result given a body, and failed on the four before the change; `ProblemDetailsTests.GetOrdersByStatus_WithAnUnknownStatus_ShouldSayWhichInTheBadRequest` checks the type and detail on the wire.
