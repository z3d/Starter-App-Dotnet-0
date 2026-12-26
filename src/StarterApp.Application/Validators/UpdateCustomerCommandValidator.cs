namespace StarterApp.Application.Validators;

public class UpdateCustomerCommandValidator : IValidator<UpdateCustomerCommand>
{
    public IEnumerable<ValidationError> Validate(UpdateCustomerCommand request)
    {
        if (request.Id <= 0)
            yield return new ValidationError(nameof(request.Id), "Id must be a positive integer");

        if (string.IsNullOrWhiteSpace(request.Name))
            yield return new ValidationError(nameof(request.Name), "Name is required");
        else if (request.Name.Length > Customer.MaxNameLength)
            yield return new ValidationError(nameof(request.Name), $"Name must not exceed {Customer.MaxNameLength} characters");
        // PostgreSQL refuses one, but an older form is refused before the text gets there.
        else if (request.Name.Contains('\0', StringComparison.Ordinal))
            yield return new ValidationError(nameof(request.Name), "Name must not hold a control character");

        if (string.IsNullOrWhiteSpace(request.Email))
            yield return new ValidationError(nameof(request.Email), "Email is required");
        else if (request.Email.Length > Email.MaxEmailLength)
            yield return new ValidationError(nameof(request.Email), $"Email must not exceed {Email.MaxEmailLength} characters");
        else if (!Email.IsValidAddress(request.Email))
            yield return new ValidationError(nameof(request.Email), "Email must be a valid email address");

        foreach (var error in SeenVersion.Errors(request.SeenVersion))
            yield return error;
    }
}
