using Content.Server._CMU14.ZLevels.Core;
using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared._CMU14.ZLevels.Core.Components;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;

namespace Content.Server._CMU14.ZLevels.Mapping;

/// <summary>
///     Moves the mapping player one level up or down inside their z-network, preserving their world position.
///     Used by the level arrows in the mapping screen.
/// </summary>
[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class CMUMappingMoveZLevelCommand : LocalizedEntityCommands
{
    [Dependency] private CMUZLevelsSystem _zLevel = default!;

    public override string Command => "znetwork-move-level";
    public override string Description => "Moves to the z-level above or below the current one. Usage: znetwork-move-level <up|down>";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        EntityUid? playerEnt = player.AttachedEntity;

        // AdminObserver (spectator mode) has no AttachedEntity. In that case fall back to any
        // entity with a CMUZPhysicsComponent so the admin can still move between z-levels while mapping.
        if (playerEnt is not { Valid: true })
        {
            var query = EntityManager.EntityQueryEnumerator<CMUZPhysicsComponent>();
            while (query.MoveNext(out var uid, out _))
            {
                playerEnt = uid;
                break;
            }

            if (playerEnt is not { Valid: true })
            {
                shell.WriteError("You are in observer mode and no controllable entity was found. Possess an entity first.");
                return;
            }
        }

        if (args.Length != 1)
        {
            shell.WriteError("Usage: znetwork-move-level <up|down>");
            return;
        }

        var offset = args[0].ToLowerInvariant() switch
        {
            "up" => 1,
            "down" => -1,
            _ => 0,
        };

        if (offset == 0)
        {
            shell.WriteError("Expected 'up' or 'down'.");
            return;
        }

        if (!_zLevel.TryMove(playerEnt.Value, offset))
        {
            shell.WriteError($"There is no z-level {(offset > 0 ? "above" : "below")} the current one.");
            return;
        }
    }
}
