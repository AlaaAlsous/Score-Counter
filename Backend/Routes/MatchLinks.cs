using System.Security.Claims;
using Backend.Hubs;
using Backend.Services;
using Microsoft.AspNetCore.SignalR;
using Shared;

public static class MatchLinkEndpoints
{
    public static void MapMatchLinkEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/match/{id}").RequireAuthorization();

        group.MapGet("/links", (string id, ClaimsPrincipal principal, HttpContext http, PlayerLinks links) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(links.GetLinks(id, UserId(principal)));
        });

        app.MapGroup("/api/match/{id}").RequireAuthorization().RequireMatchEditor().RequireFreeStorage().MapPost("/join", async (string id, ClaimsPrincipal principal, MatchStore store, PlayerLinks links, IHubContext<MatchEventHub> hub) =>
        {
            var userName = principal.Identity!.Name!;
            if (!store.TryGetMatch(id, out var match)) return Results.NotFound("Match not found.");
            if (match!.IsFinished) return Results.BadRequest("Match is finished and cannot be modified.");
            if (match.PlayersLocked) return Results.BadRequest("Players are locked for this match.");
            if (match.Players.Count >= MatchLimits.Players || (match.MaxPlayers > 0 && match.Players.Count >= match.MaxPlayers))
                return Results.BadRequest("Match is full.");
            if (links.GetLinks(id, UserId(principal)).MyPlayerId is not null)
                return Results.BadRequest("You are already in this match.");
            if (match.Players.Any(p => p.Name.Equals(userName, StringComparison.OrdinalIgnoreCase)))
                return Results.BadRequest($"There is already a player named {userName}. Is it you? Choose \"That's me\" next to the name.");

            if (!store.AddPlayer(id, userName, out var player)) return Results.Conflict("Could not join the match. Try again.");
            if (!links.TryLink(id, player!.Id, UserId(principal)))
            {
                store.RemovePlayer(id, player.Id, out _, out _);
                return Results.Conflict("Could not join the match. Try again.");
            }

            await hub.Clients.Group(id).SendAsync("PlayerAdded", player);
            return Results.Ok(player);
        });

        group.MapGroup("").RequireFreeStorage().MapPost("/player/{playerId:guid}/claim", async (string id, Guid playerId, ClaimsPrincipal principal, PlayerLinks links, IHubContext<MatchEventHub> hub) =>
        {
            if (!links.TryLink(id, playerId, UserId(principal)))
                return Results.Conflict("The player is already taken, or you are already in this match.");
            await hub.Clients.Group(id).SendAsync("PlayerLinksChanged");
            return Results.NoContent();
        });

        group.MapDelete("/claim", async (string id, ClaimsPrincipal principal, PlayerLinks links, IHubContext<MatchEventHub> hub) =>
        {
            if (!links.Unlink(id, UserId(principal))) return Results.NotFound("You are not in this match.");
            await hub.Clients.Group(id).SendAsync("PlayerLinksChanged");
            return Results.NoContent();
        });
    }

    private static string UserId(ClaimsPrincipal principal) => principal.FindFirstValue(ClaimTypes.NameIdentifier)!;
}
