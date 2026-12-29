using System.Security.Claims;
using Backend.Services;

public static class MatchOwnerFilter
{
    // Hiding the buttons is not enough: every address that changes a match needs this.
    public static RouteGroupBuilder RequireMatchEditor(this RouteGroupBuilder group)
    {
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (http.GetRouteValue("id") is string id)
            {
                var ownerId = http.RequestServices.GetRequiredService<MatchStore>().GetOwnerId(id);
                if (!MatchStore.CanEdit(ownerId, http.User.FindFirstValue(ClaimTypes.NameIdentifier)))
                    return Results.Json("Only the person who created this match can change it.", statusCode: StatusCodes.Status403Forbidden);
            }
            return await next(context);
        });
        return group;
    }
}
