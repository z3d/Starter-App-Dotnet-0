using Microsoft.AspNetCore.Mvc;
using StarterApp.Application.Infrastructure.Validation;

namespace StarterApp.Api.Endpoints;

public class OrderEndpoints : IEndpointDefinition
{
    public void DefineEndpoints(WebApplication app)
    {
        var orders = app.MapGroup("/api/v1/orders")
            .WithTags("Orders")
            .RequireAuthorization();

        orders.MapGet("/{id:guid}", GetOrder)
            .WithName("GetOrder")
            .WithSummary("Get order by ID")
            .RequireScope("orders:read")
            .Produces<OrderWithItemsReadModel>(200, "application/json")
            .ProducesProblem(404)
            .ProducesProblem(500);

        orders.MapGet("/customer/{customerId:int}", GetOrdersByCustomer)
            .WithName("GetOrdersByCustomer")
            .WithSummary("Get orders by customer ID")
            .RequireScope("orders:read")
            .Produces<PagedResponse<OrderReadModel>>(200, "application/json")
            .ProducesProblem(500);

        orders.MapGet("/status/{status}", GetOrdersByStatus)
            .WithName("GetOrdersByStatus")
            .WithSummary("Get orders by status")
            .RequireScope("orders:read")
            .Produces<PagedResponse<OrderReadModel>>(200, "application/json")
            .ProducesProblem(500);

        orders.MapPost("/", CreateOrder)
            .WithName("CreateOrder")
            .WithSummary("Create a new order")
            .RequireScope("orders:write")
            .SecuredBy2Fa()
            .Accepts<CreateOrderCommand>("application/json")
            .Produces<OrderDto>(201, "application/json")
            .ProducesProblem(400)
            .ProducesProblem(422)
            .ProducesProblem(500);

        orders.MapPut("/{id:guid}/status", UpdateOrderStatus)
            .WithAuditAction(AuditAction.StatusChange)
            .WithName("UpdateOrderStatus")
            .WithSummary("Update order status")
            .RequireScope("orders:write")
            .SecuredBy2Fa()
            .Accepts<UpdateOrderStatusCommand>("application/json")
            .Produces<OrderDto>(200, "application/json")
            .ProducesProblem(400)
            .ProducesProblem(404)
            .ProducesProblem(409)
            .ProducesProblem(500);

        orders.MapPost("/{id:guid}/cancel", CancelOrder)
            .WithAuditAction(AuditAction.StatusChange)
            .WithName("CancelOrder")
            .WithSummary("Cancel an order")
            .RequireScope("orders:write")
            .SecuredBy2Fa()
            .Produces<OrderDto>(200, "application/json")
            .ProducesProblem(400)
            .ProducesProblem(404)
            .ProducesProblem(409)
            .ProducesProblem(500);
    }

    private static async Task<IResult> GetOrder(Guid id, IMediator mediator, ILogger<OrderEndpoints> logger, CancellationToken cancellationToken)
    {
        var query = new GetOrderByIdQuery { Id = id };
        var result = await mediator.SendAsync(query, cancellationToken);

        if (result == null)
        {
            logger.LogWarning("Order with ID: {Id} not found", id);
            return Results.NotFound();
        }

        return Results.Ok(result);
    }

    private static async Task<IResult> GetOrdersByCustomer(int customerId, IMediator mediator, CancellationToken cancellationToken, int page = 1, int pageSize = 50)
    {
        var query = new GetOrdersByCustomerQuery { CustomerId = customerId, Page = page, PageSize = pageSize };
        return await mediator.PagedAsync(query, pageSize, cancellationToken);
    }

    private static async Task<IResult> GetOrdersByStatus(string status, IMediator mediator, CancellationToken cancellationToken, int page = 1, int pageSize = 50)
    {
        if (!EnumNamesMiddleware.TryReadName<OrderStatus>(status, out var orderStatus))
        {
            var validStatuses = string.Join(", ", Enum.GetNames<OrderStatus>());
            return Results.Problem(detail: $"Invalid status '{status}'. Valid values: {validStatuses}", statusCode: StatusCodes.Status400BadRequest);
        }

        var query = new GetOrdersByStatusQuery { Status = orderStatus, Page = page, PageSize = pageSize };
        return await mediator.PagedAsync(query, pageSize, cancellationToken);
    }

    private static async Task<IResult> CreateOrder(
        CreateOrderCommand command,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        command.IdempotencyKey = idempotencyKey;
        var result = await mediator.SendAsync(command, cancellationToken);
        return Results.Created($"/api/v1/orders/{result.Id}", result);
    }

    private static async Task<IResult> UpdateOrderStatus(Guid id, UpdateOrderStatusCommand command, IMediator mediator, CancellationToken cancellationToken)
    {
        if (id != command.OrderId)
        {
            return Results.Problem(detail: "ID in URL does not match ID in request body", statusCode: StatusCodes.Status400BadRequest);
        }

        var result = await mediator.SendAsync(command, cancellationToken);
        return Results.Ok(result);
    }

    private static async Task<IResult> CancelOrder(Guid id, IMediator mediator, CancellationToken cancellationToken)
    {
        var command = new CancelOrderCommand { OrderId = id };
        var result = await mediator.SendAsync(command, cancellationToken);
        return Results.Ok(result);
    }
}
