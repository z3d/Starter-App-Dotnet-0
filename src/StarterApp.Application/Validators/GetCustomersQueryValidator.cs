namespace StarterApp.Application.Validators;

public class GetCustomersQueryValidator : IValidator<GetCustomersQuery>
{
    public IEnumerable<ValidationError> Validate(GetCustomersQuery request)
    {
        if (request.Page <= 0)
            yield return new ValidationError(nameof(request.Page), "Page must be a positive integer");
        else if (request.Page > 100_000)
            yield return new ValidationError(nameof(request.Page), "Page cannot exceed 100000");

        if (request.PageSize <= 0)
            yield return new ValidationError(nameof(request.PageSize), "PageSize must be a positive integer");
        else if (request.PageSize > 100)
            yield return new ValidationError(nameof(request.PageSize), "PageSize cannot exceed 100");

        if (request.Search?.Length > 100)
            yield return new ValidationError(nameof(request.Search), "Search cannot exceed 100 characters");
    }
}
