namespace StarterApp.Application.Commands;

public class UpdateCustomerCommand : ICommand, IRequest<CustomerDto>, IOwnerAuthorizedMutation
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    // The version the form was filled in from.
    public string? SeenVersion { get; set; }
}

public class UpdateCustomerCommandHandler : IRequestHandler<UpdateCustomerCommand, CustomerDto>
{
    private readonly ApplicationDbContext _dbContext;
    private readonly ICacheInvalidator _cacheInvalidator;
    private readonly IOwnerOnlyPolicy _ownerOnlyPolicy;
    private readonly ILogger<UpdateCustomerCommandHandler> _logger;

    public UpdateCustomerCommandHandler(ApplicationDbContext dbContext, ICacheInvalidator cacheInvalidator, IOwnerOnlyPolicy ownerOnlyPolicy, ILogger<UpdateCustomerCommandHandler> logger)
    {
        _dbContext = dbContext;
        _cacheInvalidator = cacheInvalidator;
        _ownerOnlyPolicy = ownerOnlyPolicy;
        _logger = logger;
    }

    public async Task<CustomerDto> HandleAsync(UpdateCustomerCommand command, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Handling UpdateCustomerCommand to return CustomerDto for Customer {CustomerId}", command.Id);

        _logger.LogInformation("Updating customer {Id} with EF Core", command.Id);

        var customer = await _dbContext.Customers.FindAsync([command.Id], cancellationToken);
        if (customer == null)
        {
            _logger.LogWarning("Customer {Id} not found for update", command.Id);
            throw new EntityNotFoundException($"Customer with ID {command.Id} not found");
        }

        _ownerOnlyPolicy.Authorize(customer.OwnerSubject, customer.TenantId);
        SeenVersion.Ensure(command.SeenVersion, SeenVersion.Of(customer.RowVersion), customer.LastUpdated != customer.DateCreated, "The customer has");

        var email = Email.Create(command.Email);
        await EnsureEmailIsUniqueAsync(email.Value, command.Id, customer.OwnerSubject, customer.TenantId, cancellationToken);

        customer.UpdateDetails(command.Name, email);

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueConstraintViolation("ix_customers_tenant_id_owner_subject_email"))
        {
            throw new DomainRuleException("A customer with that email already exists", ex);
        }

        await _cacheInvalidator.InvalidateCustomerAsync(customer.Id, cancellationToken);
        _logger.LogInformation("Updated customer with ID: {CustomerId}", customer.Id);

        return new CustomerDto
        {
            Id = customer.Id,
            Version = SeenVersion.Of(customer.RowVersion),
            Name = customer.Name,
            Email = customer.Email.Value,
            DateCreated = customer.DateCreated,
            IsActive = customer.IsActive
        };
    }

    private async Task EnsureEmailIsUniqueAsync(string email, int customerId, string ownerSubject, string tenantId, CancellationToken cancellationToken)
    {
        var emailExists = await _dbContext.Customers
            .AsNoTracking()
            .AnyAsync(customer =>
                customer.Id != customerId &&
                customer.Email.Value == email &&
                customer.OwnerSubject == ownerSubject &&
                customer.TenantId == tenantId,
                cancellationToken);

        if (emailExists)
            throw new DomainRuleException("A customer with that email already exists");
    }
}
