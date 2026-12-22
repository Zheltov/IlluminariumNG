using System.Collections.Immutable;
using System.Numerics;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal readonly record struct LuminaireReference(Guid Version, int Index);
internal sealed record AgentRoomSnapshot(ImmutableArray<RoomPoint> Vertices, double Height);
internal sealed record AgentLightSnapshot(LuminaireReference Reference, Vector2 Position, LuminairePlacement Placement);
internal sealed record AgentSceneSnapshot(Guid Version, AgentRoomSnapshot? Room, ImmutableArray<AgentLightSnapshot> Lights);
internal sealed record AgentCatalogModel(Guid Id, string Name, string Manufacturer);
internal sealed record AddAgentLuminaire(Guid ModelId, Vector2 Position, LuminairePlacement Placement);
internal sealed record UpdateAgentLuminaire(LuminaireReference Reference, Vector2 Position, LuminairePlacement Placement);

internal sealed class AgentLuminaireOperations(EditorScene scene, ILuminaireCatalogStore catalog)
{
    public AgentSceneSnapshot ReadScene()
    {
        var version = scene.SceneVersion;
        var room = scene.RoomOrNull is { } current
            ? new AgentRoomSnapshot([.. current.Vertices], current.Height)
            : null;
        return new AgentSceneSnapshot(version, room,
            [.. scene.Lights.Select((light, index) =>
                new AgentLightSnapshot(new LuminaireReference(version, index), light.Position, light.Placement))]);
    }

    public IReadOnlyList<AgentCatalogModel> SearchModels(string query)
    {
        query = query.Trim();
        return [.. catalog.Load()
            .Where(model => model.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                model.Manufacturer.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(model => new AgentCatalogModel(model.Id, model.Name, model.Manufacturer))];
    }

    public bool TryApply(Guid version, IReadOnlyList<AddAgentLuminaire> additions,
        IReadOnlyList<UpdateAgentLuminaire> updates, out string? error)
    {
        if (scene.SceneVersion != version)
        {
            error = "Снимок сцены устарел.";
            return false;
        }

        if (scene.HasActiveGesture)
        {
            error = "Сначала завершите текущий жест.";
            return false;
        }

        if (additions.Count == 0 && updates.Count == 0)
        {
            error = null;
            return true;
        }

        if (scene.RoomOrNull is not { } room)
        {
            error = "Сначала постройте помещение.";
            return false;
        }

        var candidates = scene.Lights.ToList();
        var seen = new HashSet<int>();
        foreach (var update in updates)
        {
            var reference = update.Reference;
            if (reference.Version != version || reference.Index < 0 || reference.Index >= candidates.Count ||
                !seen.Add(reference.Index))
            {
                error = "Неизвестная или повторная ссылка на светильник.";
                return false;
            }

            error = EditorScene.ValidateLightProperties(room, update.Position, update.Placement);
            if (error is not null)
                return false;
            candidates[reference.Index] = candidates[reference.Index] with
            {
                Position = update.Position,
                Placement = update.Placement.Normalize()
            };
        }

        var models = additions.Count == 0 ? [] : catalog.Load();
        foreach (var addition in additions)
        {
            var model = models.FirstOrDefault(item => item.Id == addition.ModelId);
            if (model is null)
            {
                error = "Модель светильника не найдена в каталоге.";
                return false;
            }

            error = EditorScene.ValidateLightProperties(room, addition.Position, addition.Placement);
            if (error is not null)
                return false;
            var source = model.Distribution;
            var distribution = new Photometry([.. source.Vertical], [.. source.Horizontal],
                [.. source.Candela.Select(values => values.ToArray())], source.Type);
            candidates.Add(new Luminaire(addition.Position, distribution, addition.Placement.Normalize()));
        }

        if (!candidates.SequenceEqual(scene.Lights))
            scene.ApplyLightBatch(candidates);
        error = null;
        return true;
    }
}
