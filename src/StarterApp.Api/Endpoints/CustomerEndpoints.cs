namespace StarterApp.Api.Endpoints;

public class CustomerEndpoints : IEndpointDefinition
{
    public void DefineEndpoints(WebApplication app)
    {
        var customers = app.MapGroup("/api/v1/customers")
            .WithTags("Customers")
            .RequireAuthorization();

        customers.MapGet("/", GetCustomers)
            .WithName("GetCustomers")
            .WithSummary("Get all customers")
            .RequireScope("customers:read")
            .Produces<PagedResponse<CustomerReadModel>>(200, "application/json")
            .ProducesProblem(500);

        customers.MapGet("/{id:int}", GetCustomer)
            .WithName("GetCustomer")
            .WithSummary("Get customer by ID")
            .RequireScope("customers:read")
            .Produces<CustomerReadModel>(200, "application/json")
            .ProducesProblem(404)
            .ProducesProblem(500);

        customers.MapPost("/", CreateCustomer)
            .WithName("CreateCustomer")
            .WithSummary("Create a new customer")
            .RequireScope("customers:write")
            .SecuredBy2Fa()
            .Accepts<CreateCustomerCommand>("application/json")
            .Produces<CustomerDto>(201, "application/json")
            .ProducesProblem(400)
            .ProducesProblem(500);

        customers.MapPut("/{id:int}", UpdateCustomer)
            .WithName("UpdateCustomer")
            .WithSummary("Update an existing customer")
            .RequireScope("customers:write")
            .SecuredBy2Fa()
            .Accepts<UpdateCustomerCommand>("application/json")
            .Produces<CustomerDto>(200, "application/json")
            .ProducesProblem(400)
            .ProducesProblem(404)
            .ProducesProblem(409)
            .ProducesProblem(500);

        customers.MapDelete("/{id:int}", DeleteCustomer)
            .WithName("DeleteCustomer")
            .WithSummary("Delete a customer")
            .RequireScope("customers:write")
            .SecuredBy2Fa()
            .Produces(204)
            .ProducesProblem(404)
            .ProducesProblem(409)
            .ProducesProblem(500);
    }

    private static async Task<IResult> GetCustomers(IMediator mediator, CancellationToken cancellationToken, int page = 1, int pageSize = 50, string? search = null)
    {
        var query = new GetCustomersQuery { Page = page, PageSize = pageSize, Search = search };
        return await mediator.PagedAsync(query, pageSize, cancellationToken);
    }

    private static async Task<IResult> GetCustomer(int id, IMediator mediator, ILogger<CustomerEndpoints> logger, CancellationToken cancellationToken)
    {
        var query = new GetCustomerQuery(id);
        var result = await mediator.SendAsync(query, cancellationToken);

        if (result == null)
        {
            logger.LogWarning("Customer with ID: {Id} not found", id);
            return Results.NotFound();
        }

        return Results.Ok(result);
    }

    private static async Task<IResult> CreateCustomer(CreateCustomerCommand command, IMediator mediator, CancellationToken cancellationToken)
    {
        var result = await mediator.SendAsync(command, cancellationToken);
        return Results.Created($"/api/v1/customers/{result.Id}", result);
    }

    private static async Task<IResult> UpdateCustomer(int id, UpdateCustomerCommand command, IMediator mediator, CancellationToken cancellationToken)
    {
        if (id != command.Id)
        {
            return Results.Problem(detail: "ID in URL does not match ID in request body", statusCode: StatusCodes.Status400BadRequest);
        }

        return Results.Ok(await mediator.SendAsync(command, cancellationToken));
    }

    private static async Task<IResult> DeleteCustomer(int id, IMediator mediator, CancellationToken cancellationToken)
    {
        await mediator.SendAsync(new DeleteCustomerCommand { Id = id }, cancellationToken);
        return Results.NoContent();
    }
}
