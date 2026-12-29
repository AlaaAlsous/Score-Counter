using System.Security.Claims;
using Backend.Hubs;
using Backend.Services;
using Microsoft.AspNetCore.SignalR;
using Shared;

public static class MatchEndpoints
{
    public const string NewMatchPolicy = "new-match";
    public const string ChangePolicy = "match-change";

    private static readonly string PlayerNameTooLong = $"Player names can have at most {MatchLimits.PlayerNameLength} characters.";

    private const string InvalidCharacters = "Names cannot have control characters.";

    private static string? ValidateMatch(MatchRequestDto request)
    {
        if (request.GameName.Length > MatchLimits.GameNameLength)
            return $"GameName can have at most {MatchLimits.GameNameLength} characters.";
        if (request.MaxPlayers < 0 || request.MaxPlayers > MatchLimits.Players)
            return $"MaxPlayers must be between 0 and {MatchLimits.Players}.";
        if (request.StartScore < -MatchLimits.Score || request.StartScore > MatchLimits.Score)
            return $"StartScore must be between {-MatchLimits.Score} and {MatchLimits.Score}.";

        var names = (request.PlayerNames ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();
        if (names.Count > (request.MaxPlayers > 0 ? request.MaxPlayers : MatchLimits.Players))
            return "There are more players than the match allows.";
        if (names.Any(n => n.Length > MatchLimits.PlayerNameLength))
            return PlayerNameTooLong;
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count)
            return "Player names must be unique.";
        if (names.Append(request.GameName).Any(n => n.Any(char.IsControl)))
            return InvalidCharacters;
        if (request.MaxScore is 41 or 101 && names.Count != 4)
            return $"A match to {request.MaxScore} needs exactly 4 players.";
        return null;
    }

    public static void MapMatchEndpoints(this WebApplication app)
    {
        var creates = app.MapGroup("").RequireRateLimiting(NewMatchPolicy).RequireMatchEditor().RequireFreeStorage(isNewMatch: true);
        var changes = app.MapGroup("").RequireRateLimiting(ChangePolicy).RequireMatchEditor();
        var additions = changes.MapGroup("").RequireFreeStorage();

        app.MapGet("/api/match/{id}", (string id, ClaimsPrincipal principal, MatchStore store) =>
        {
            if (string.IsNullOrWhiteSpace(id))
                return Results.BadRequest("Match ID is required.");
            if (store.TryGetMatch(id, out var match))
            {
                var ownerId = store.GetOwnerId(id);
                match!.OnlyOwnerEdits = ownerId is not null;
                match.CanEdit = MatchStore.CanEdit(ownerId, principal.FindFirstValue(ClaimTypes.NameIdentifier));
                return Results.Ok(match);
            }
            return Results.NotFound("Match not found.");
        });

        creates.MapPost("/api/match", (MatchRequestDto request, ClaimsPrincipal principal, MatchStore store, PlayerLinks links) =>
        {
            if (string.IsNullOrWhiteSpace(request.GameName))
                return Results.BadRequest("GameName is required.");
            if (ValidateMatch(request) is { } error)
                return Results.BadRequest(error);
            var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (request.OnlyOwnerEdits && userId is null)
                return Results.Json("Log in to create a match that only you can change.", statusCode: StatusCodes.Status401Unauthorized);
            var match = store.CreateMatch(request, request.OnlyOwnerEdits ? userId : null);
            var me = match.Players.FirstOrDefault(p => p.Name.Equals(request.MyPlayerName?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (me is not null && userId is not null)
                links.TryLink(match.Id, me.Id, userId);
            var url = $"/match/{match.Id}";
            return Results.Created(url, new MatchResponseDto { Id = match.Id, Url = url });
        });

        creates.MapPost("/api/match/{id}/reset", async (string id, MatchStore store, PlayerLinks links, IHubContext<MatchEventHub> hub) =>
        {
            if (string.IsNullOrWhiteSpace(id))
                return Results.BadRequest("Match ID is required.");
            if (!store.TryGetMatch(id, out var match))
                return Results.NotFound("Match not found.");

            var resetRequest = new MatchRequestDto
            {
                GameName = match!.GameName,
                HighScoreWins = match.HighScoreWins,
                MaxPlayers = match.MaxPlayers,
                PlayersLocked = match.PlayersLocked,
                StartScore = match.StartScore,
                MaxScore = match.MaxScore,
                TwoTeamMode = match.TwoTeamMode,
                PlayerNames = match.OriginalPlayerNames.ToList()
            };
            var newMatch = store.CreateMatch(resetRequest, store.GetOwnerId(id));
            var samePlayers = match.Players.Join(newMatch.Players, p => p.Name, p => p.Name, (from, to) => (From: from, To: to)).ToList();
            links.Copy(id, samePlayers.Select(p => (p.From.Id, p.To.Id)).ToList(), newMatch.Id);
            foreach (var (from, to) in samePlayers)
                store.UpdatePlayerTeam(newMatch.Id, to.Id, from.Team, out _, out _);
            var url = $"/match/{newMatch.Id}";
            await hub.Clients.Group(id).SendAsync("MatchReset", url);
            return Results.Created(url, new MatchResponseDto { Id = newMatch.Id, Url = url });
        });

        creates.MapPost("/api/match/{id}/clone", (string id, MatchStore store, PlayerLinks links, IHubContext<MatchEventHub> hub) =>
        {
            if (string.IsNullOrWhiteSpace(id))
                return Results.BadRequest("Match ID is required.");
            if (!store.TryGetMatch(id, out var match))
                return Results.NotFound("Match not found.");

            var cloneRequest = new MatchRequestDto
            {
                GameName = match!.GameName,
                HighScoreWins = match.HighScoreWins,
                MaxPlayers = match.MaxPlayers,
                PlayersLocked = match.PlayersLocked,
                StartScore = match.StartScore,
                MaxScore = match.MaxScore,
                TwoTeamMode = match.TwoTeamMode,
                PlayerNames = match.Players.Select(p => p.Name).ToList()
            };
            var clonedMatch = store.CreateMatch(cloneRequest, store.GetOwnerId(id));
            links.Copy(id, match.Players.Zip(clonedMatch.Players, (from, to) => (from.Id, to.Id)).ToList(), clonedMatch.Id);

            foreach (var (originalPlayer, clonedPlayer) in match.Players.Zip(clonedMatch.Players.ToList()))
            {
                store.UpdatePlayerTeam(clonedMatch.Id, clonedPlayer.Id, originalPlayer.Team, out _, out _);
                if (clonedPlayer.Score != originalPlayer.Score)
                {
                    store.UpdatePlayerScore(clonedMatch.Id, clonedPlayer.Id, originalPlayer.Score, null, null, out _, out _);
                }
            }

            var url = $"/match/{clonedMatch.Id}";
            return Results.Created(url, new MatchResponseDto { Id = clonedMatch.Id, Url = url });
        });

        additions.MapPost("/api/match/{id}/player", async (string id, string playerName, MatchStore store, IHubContext<MatchEventHub> hub) =>
        {
            if (string.IsNullOrWhiteSpace(id)) return Results.BadRequest("Match ID is required.");
            if (string.IsNullOrWhiteSpace(playerName)) return Results.BadRequest("Player name is required.");
            playerName = playerName.Trim();
            if (playerName.Length > MatchLimits.PlayerNameLength) return Results.BadRequest(PlayerNameTooLong);
            if (playerName.Any(char.IsControl)) return Results.BadRequest(InvalidCharacters);
            if (!store.TryGetMatch(id, out var match)) return Results.NotFound("Match not found.");
            if (match!.IsFinished) return Results.BadRequest("Match is finished and cannot be modified.");
            if (match.PlayersLocked) return Results.BadRequest("Players are locked for this match.");
            if (match.MaxPlayers > 0 && match.Players.Count >= match.MaxPlayers) return Results.BadRequest("Match is full.");
            if (match.Players.Count >= MatchLimits.Players) return Results.BadRequest("Match is full.");
            if (match.Players.Any(p => p.Name.Equals(playerName, StringComparison.OrdinalIgnoreCase)))
                return Results.BadRequest("Player name already exists in this match.");

            if (!store.AddPlayer(id, playerName, out var newPlayer))
                return Results.Conflict("Could not add the player. Someone else changed the match at the same time.");
            await hub.Clients.Group(id).SendAsync("PlayerAdded", newPlayer);
            return Results.Ok(newPlayer);
        });

        additions.MapPut("/api/match/{id}/player/{playerId}/score", async (string id, string playerId, int? newScore, int? amount, string? operation, MatchStore store, IHubContext<MatchEventHub> hub) =>
        {
            if (string.IsNullOrWhiteSpace(id)) return Results.BadRequest("Match ID is required.");
            if (string.IsNullOrWhiteSpace(playerId)) return Results.BadRequest("Player ID is required.");
            if (!Guid.TryParse(playerId, out var playerGuid)) return Results.BadRequest("Invalid player ID.");
            if (!newScore.HasValue && (amount is not > 0 || operation is not ("increase" or "decrease")))
                return Results.BadRequest("Either newScore or a positive amount with the operation increase or decrease is required.");
            if (!store.TryGetMatch(id, out var match)) return Results.NotFound("Match not found.");
            if (match!.IsFinished) return Results.BadRequest("Match is finished and cannot be modified.");

            if (!store.UpdatePlayerScore(id, playerGuid, newScore, amount, operation, out var updated, out var entry))
                return Results.NotFound("Player not found in match.");
            await hub.Clients.Group(id).SendAsync("ScoreChanged", playerGuid, updated!.Score);
            if (entry is not null)
                await hub.Clients.Group(id).SendAsync("ScoreHistoryEntry", entry);
            return Results.Ok(updated);
        });

        additions.MapPut("/api/match/{id}/player/{playerId}/name", async (string id, string playerId, string newName, MatchStore store, IHubContext<MatchEventHub> hub) =>
        {
            if (string.IsNullOrWhiteSpace(id)) return Results.BadRequest("Match ID is required.");
            if (string.IsNullOrWhiteSpace(playerId)) return Results.BadRequest("Player ID is required.");
            if (string.IsNullOrWhiteSpace(newName)) return Results.BadRequest("New name is required.");
            if (newName.Trim().Length > MatchLimits.PlayerNameLength) return Results.BadRequest(PlayerNameTooLong);
            if (newName.Trim().Any(char.IsControl)) return Results.BadRequest(InvalidCharacters);
            if (!store.CheckNameForUniqueness(id, newName, playerId)) return Results.BadRequest("Name is already taken.");
            if (!Guid.TryParse(playerId, out var playerGuid)) return Results.BadRequest("Invalid player ID.");
            if (!store.TryGetMatch(id, out var match)) return Results.NotFound("Match not found.");
            if (match!.IsFinished) return Results.BadRequest("Match is finished and cannot be modified.");

            if (!store.UpdatePlayerName(id, playerGuid, newName, out var updated))
                return Results.NotFound("Player not found or name already taken.");
            var trimmedName = newName.Trim();
            await hub.Clients.Group(id).SendAsync("PlayerRenamed", playerGuid, trimmedName);
            await hub.Clients.Group(id).SendAsync("ScoreHistoryRenamed", playerGuid, trimmedName);
            return Results.Ok(updated);
        });

        changes.MapDelete("/api/match/{id}/player/{playerId}", async (string id, string playerId, MatchStore store, IHubContext<MatchEventHub> hub) =>
        {
            if (string.IsNullOrWhiteSpace(id)) return Results.BadRequest("Match ID is required.");
            if (string.IsNullOrWhiteSpace(playerId)) return Results.BadRequest("Player ID is required.");
            if (!Guid.TryParse(playerId, out var playerGuid)) return Results.BadRequest("Invalid player ID.");
            if (!store.TryGetMatch(id, out var match)) return Results.NotFound("Match not found.");
            if (match!.IsFinished) return Results.BadRequest("Match is finished and cannot be modified.");

            if (match.PlayersLocked) return Results.BadRequest("Players are locked for this match.");

            if (!store.RemovePlayer(id, playerGuid, out var removed, out var playerName))
                return Results.NotFound("Player not found in match.");
            await hub.Clients.Group(id).SendAsync("PlayerRemoved", playerId);
            await hub.Clients.Group(id).SendAsync("PlayerHistoryRemoved", playerName);
            return Results.Ok(removed);
        });

        app.MapGet("/api/match/{id}/history", (string id, MatchStore store) =>
        {
            if (string.IsNullOrWhiteSpace(id))
                return Results.BadRequest("Match ID is required.");
            if (!store.TryGetMatch(id, out _))
                return Results.NotFound("Match not found.");

            var history = store.GetScoreHistory(id);
            return Results.Ok(history);
        });

        changes.MapPost("/api/match/{id}/history/{entryId:guid}/undo", async (string id, Guid entryId, MatchStore store, IHubContext<MatchEventHub> hub) =>
        {
            if (!store.TryGetMatch(id, out var match)) return Results.NotFound("Match not found.");
            if (match!.IsFinished) return Results.BadRequest("Match is finished and cannot be modified.");
            if (!store.UndoScore(id, entryId, out var updated))
                return Results.Conflict("The score has already been changed or undone.");

            await hub.Clients.Group(id).SendAsync("ScoreUndone", entryId, updated!.Id, updated.Score);
            return Results.Ok(updated);
        });

        app.MapGet("/api/match/{id}/rounds", (string id, MatchStore store) => Results.Ok(store.GetRounds(id)));

        additions.MapPost("/api/match/{id}/rounds", async (string id, RoundRequestDto request, MatchStore store, IHubContext<MatchEventHub> hub) =>
        {
            if (!store.TryGetMatch(id, out var match)) return Results.NotFound("Match not found.");
            if (match!.IsFinished) return Results.BadRequest("Match is finished and cannot be modified.");
            if (CardGames.Check(match, request.Players ?? []) is { } error) return Results.BadRequest(error);
            if (MatchResults.IsDecided(match)) return Results.BadRequest("The match is already decided. End it, or undo the last round.");
            if (!store.AddRound(id, request)) return Results.Conflict("Someone else has already changed the rounds. Check the scores and try again.");

            await hub.Clients.Group(id).SendAsync("RoundsChanged");
            return Results.Ok();
        });

        changes.MapPost("/api/match/{id}/rounds/{number:int}/undo", async (string id, int number, MatchStore store, IHubContext<MatchEventHub> hub) =>
        {
            if (!store.TryGetMatch(id, out var match)) return Results.NotFound("Match not found.");
            if (match!.IsFinished) return Results.BadRequest("Match is finished and cannot be modified.");
            if (!store.UndoRound(id, number)) return Results.Conflict("The round is already undone, or a score was changed after it. Undo that change first.");

            await hub.Clients.Group(id).SendAsync("RoundsChanged");
            return Results.Ok();
        });

        changes.MapPut("/api/match/{id}/player/{playerId}/team", async (string id, string playerId, int team, MatchStore store, IHubContext<MatchEventHub> hub) =>
        {
            if (string.IsNullOrWhiteSpace(id)) return Results.BadRequest("Match ID is required.");
            if (string.IsNullOrWhiteSpace(playerId)) return Results.BadRequest("Player ID is required.");
            if (!Guid.TryParse(playerId, out var playerGuid)) return Results.BadRequest("Invalid player ID.");

            if (!store.UpdatePlayerTeam(id, playerGuid, team, out var updated, out var errorMessage))
                return Results.BadRequest(errorMessage);

            await hub.Clients.Group(id).SendAsync("PlayerTeamChanged", playerGuid, updated!.Team);

            return Results.Ok(updated);
        });

        changes.MapPost("/api/match/{id}/teams", async (string id, bool enabled, MatchStore store, IHubContext<MatchEventHub> hub) =>
        {
            if (string.IsNullOrWhiteSpace(id)) return Results.BadRequest("Match ID is required.");
            if (!store.SetTwoTeamMode(id, enabled, out var match)) return Results.NotFound("Match not found or is finished.");
            await hub.Clients.Group(id).SendAsync("TwoTeamModeChanged", enabled);
            return Results.Ok(match);
        });

        changes.MapPost("/api/match/{id}/finish", async (string id, MatchStore store, IHubContext<MatchEventHub> hub) =>
        {
            if (string.IsNullOrWhiteSpace(id)) return Results.BadRequest("Match ID is required.");
            if (!store.FinishMatch(id, out var match)) return Results.NotFound("Match not found.");
            await hub.Clients.Group(id).SendAsync("MatchFinished");
            return Results.Ok(match);
        });
    }
}
