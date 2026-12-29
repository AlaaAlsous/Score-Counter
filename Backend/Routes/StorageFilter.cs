using System.Security.Claims;
using Backend.Services;

public static class StorageFilter
{
    // For every address that saves more. Undoing, removing and ending a match must work when the storage is full.
    public static RouteGroupBuilder RequireFreeStorage(this RouteGroupBuilder group, bool isNewMatch = false)
    {
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var storage = http.RequestServices.GetRequiredService<Storage>();
            return await storage.FindProblem(http.User.FindFirstValue(ClaimTypes.NameIdentifier), isNewMatch) is { } problem
                ? Results.Json(problem, statusCode: StatusCodes.Status413PayloadTooLarge)
                : await next(context);
        });
        return group;
    }
}
