using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal sealed record DialogMessage(string Role, string Text, string? CallId = null, string? Name = null, JsonElement? Raw = null);
internal sealed record DialogToolCall(string Id, string Name, string Arguments);
internal sealed record DialogReply(string Text, IReadOnlyList<DialogToolCall>? Calls = null, IReadOnlyList<JsonElement>? Output = null);
internal enum DialogOutcome { Completed, Rejected, Cancelled, TimedOut, LimitReached, Failed }
internal sealed record DialogResult(DialogOutcome Outcome, string Text, bool Applied);
internal sealed class DialogModelException(string message) : Exception(message);

internal interface IDialogModel
{
    Task<DialogReply> ReplyAsync(string instructions, IReadOnlyList<DialogMessage> history, CancellationToken cancellation);
}

internal interface ISceneDispatcher
{
    Task<T> InvokeAsync<T>(Func<T> action);
}

internal sealed class SynchronizationContextSceneDispatcher(SynchronizationContext context) : ISceneDispatcher
{
    public Task<T> InvokeAsync<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Post(_ =>
        {
            try
            {
                completion.SetResult(action());
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        }, null);
        return completion.Task;
    }
}

internal sealed class LuminaireDialogSession : IDisposable
{
    internal const string Instructions = "Ты помощник редактора освещения. Уточняй неоднозначный выбор модели или экземпляра. " +
        "Не угадывай модель существующего экземпляра. Координаты и высота в метрах; углы в градусах. " +
        "Наклон измеряется от вертикали вниз, азимут в плоскости XY, крен вокруг оптической оси. " +
        "Высота null означает потолок. Прочитай сцену и найди модели до изменения. " +
        "Объедини все изменения одного запроса в один вызов apply_luminaires.";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private readonly IDialogModel _model;
    private readonly AgentLuminaireOperations _operations;
    private readonly ISceneDispatcher _dispatcher;
    private readonly TimeSpan _timeout;
    private readonly int _callLimit;
    private readonly Lock _gate = new();
    private readonly List<DialogMessage> _history = [];
    private CancellationTokenSource _projectLifetime = new();
    private bool _active;
    private long _generation;

    public LuminaireDialogSession(IDialogModel model, AgentLuminaireOperations operations, ISceneDispatcher dispatcher,
        TimeSpan? timeout = null, int callLimit = 20)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(callLimit);
        _model = model;
        _operations = operations;
        _dispatcher = dispatcher;
        _timeout = timeout ?? TimeSpan.FromSeconds(120);
        _callLimit = callLimit;
    }

    public async Task ReplaceProjectAsync(Action replace)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            ResetProject();
            replace();
            return true;
        });
    }

    private void ResetProject()
    {
        lock (_gate)
        {
            _generation++;
            _history.Clear();
            _active = false;
            _projectLifetime.Cancel();
            _projectLifetime.Dispose();
            _projectLifetime = new CancellationTokenSource();
        }
    }

    public async Task<DialogResult> SendAsync(string message, CancellationToken cancellation = default)
    {
        long generation;
        CancellationToken projectToken;
        lock (_gate)
        {
            if (_active)
                throw new InvalidOperationException("Предыдущий запрос ещё выполняется.");
            _active = true;
            generation = _generation;
            projectToken = _projectLifetime.Token;
            _history.Add(new DialogMessage("user", message));
        }

        var applied = false;
        string? rejection = null;
        var count = 0;
        using var timeout = new CancellationTokenSource(_timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, projectToken, timeout.Token);
        try
        {
            while (true)
            {
                linked.Token.ThrowIfCancellationRequested();
                DialogMessage[] request;
                lock (_gate)
                {
                    if (generation != _generation)
                        throw new OperationCanceledException();
                    request = [.. _history];
                }

                var reply = await _model.ReplyAsync(Instructions, request, linked.Token).WaitAsync(linked.Token);
                linked.Token.ThrowIfCancellationRequested();
                var calls = reply.Calls ?? [];
                lock (_gate)
                {
                    if (generation != _generation)
                        throw new OperationCanceledException();
                    if (reply.Output is { } output)
                    {
                        foreach (var item in output)
                            _history.Add(new DialogMessage("raw", "", Raw: item.Clone()));
                    }
                    else if (calls.Count == 0)
                    {
                        _history.Add(new DialogMessage("assistant", reply.Text));
                    }
                    else
                    {
                        foreach (var call in calls)
                            _history.Add(new DialogMessage("call", call.Arguments, call.Id, call.Name));
                    }
                }

                if (calls.Count == 0)
                {
                    return rejection is null
                        ? new DialogResult(DialogOutcome.Completed, reply.Text, applied)
                        : new DialogResult(DialogOutcome.Rejected, rejection, applied);
                }

                for (var i = 0; i < calls.Count; i++)
                {
                    var call = calls[i];
                    if (linked.IsCancellationRequested || count >= _callLimit)
                    {
                        CompletePending(generation, calls, i);
                        if (linked.IsCancellationRequested)
                            linked.Token.ThrowIfCancellationRequested();
                        return new DialogResult(DialogOutcome.LimitReached, WithApplied("Превышен предел вызовов инструментов.", applied), applied);
                    }

                    count++;
                    ToolResult result;
                    try
                    {
                        result = await _dispatcher.InvokeAsync(() => Execute(call, generation, applied, linked.Token));
                    }
                    catch (OperationCanceledException)
                    {
                        CompletePending(generation, calls, i);
                        throw;
                    }
                    catch (Exception)
                    {
                        CompletePending(generation, calls, i);
                        throw;
                    }

                    applied |= result.Applied;
                    if (result.Rejected && call.Name == "apply_luminaires")
                        rejection = result.Text;
                    lock (_gate)
                    {
                        if (generation == _generation)
                            _history.Add(new DialogMessage("result", result.Text, call.Id));
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            return timeout.IsCancellationRequested && !cancellation.IsCancellationRequested && !projectToken.IsCancellationRequested
                ? new DialogResult(DialogOutcome.TimedOut, WithApplied("Превышено время запроса.", applied), applied)
                : new DialogResult(DialogOutcome.Cancelled, WithApplied("Запрос отменён.", applied), applied);
        }
        catch (DialogModelException exception)
        {
            return new DialogResult(DialogOutcome.Failed, WithApplied(exception.Message, applied), applied);
        }
        catch (Exception)
        {
            return new DialogResult(DialogOutcome.Failed, WithApplied("Не удалось выполнить запрос модели или операцию редактора.", applied), applied);
        }
        finally
        {
            lock (_gate)
            {
                if (generation == _generation)
                    _active = false;
            }
        }
    }

    private void CompletePending(long generation, IReadOnlyList<DialogToolCall> calls, int start)
    {
        lock (_gate)
        {
            if (generation != _generation)
                return;
            for (var i = start; i < calls.Count; i++)
                _history.Add(new DialogMessage("result", "Вызов не выполнен: ход прерван.", calls[i].Id));
        }
    }

    private static string WithApplied(string text, bool applied) => applied
        ? text + " Правка уже применена, её можно отменить в редакторе."
        : text;

    private ToolResult Execute(DialogToolCall call, long generation, bool applied, CancellationToken cancellation)
    {
        lock (_gate)
        {
            cancellation.ThrowIfCancellationRequested();
            if (generation != _generation)
                throw new OperationCanceledException();
            try
            {
                switch (call.Name)
                {
                    case "read_scene":
                        Parse<EmptyInput>(call.Arguments);
                        var snapshot = _operations.ReadScene();
                        return new ToolResult(JsonSerializer.Serialize(new
                        {
                            snapshot.Version,
                            snapshot.Room,
                            Lights = snapshot.Lights.Select(light => new
                            {
                                light.Reference,
                                light.Position.X,
                                light.Position.Y,
                                light.Placement
                            })
                        }, JsonOptions));
                    case "search_models":
                        var search = Parse<SearchInput>(call.Arguments);
                        if (search.Query is null)
                            throw new JsonException();
                        return new ToolResult(JsonSerializer.Serialize(_operations.SearchModels(search.Query), JsonOptions));
                    case "apply_luminaires":
                        if (applied)
                            return new ToolResult("Повторная правка в одном ходе отклонена.", Rejected: true);
                        var batch = Parse<BatchInput>(call.Arguments);
                        if (batch.Additions is null || batch.Updates is null ||
                            batch.Additions.Any(item => item is null || item.Placement is null) ||
                            batch.Updates.Any(item => item is null || item.Placement is null || item.Reference is null))
                        {
                            throw new JsonException();
                        }

                        var adds = batch.Additions.Select(item => new AddAgentLuminaire(item.ModelId,
                            new Vector2(item.X, item.Y), item.Placement.ToPlacement())).ToArray();
                        var updates = batch.Updates.Select(item => new UpdateAgentLuminaire(
                            new LuminaireReference(item.Reference.Version, item.Reference.Index),
                            new Vector2(item.X, item.Y), item.Placement.ToPlacement())).ToArray();
                        var version = _operations.ReadScene().Version;
                        if (!_operations.TryApply(batch.Version, adds, updates, out var error))
                            return new ToolResult(error ?? "Правка отклонена.", Rejected: true);
                        var changed = _operations.ReadScene().Version != version;
                        return new ToolResult(changed ? "Правка применена; её можно отменить в редакторе." : "Изменений нет.", changed);
                    default:
                        return new ToolResult("Неизвестный инструмент.", Rejected: true);
                }
            }
            catch (JsonException)
            {
                return new ToolResult("Некорректные параметры инструмента.", Rejected: true);
            }
        }
    }

    private static T Parse<T>(string json) where T : class => JsonSerializer.Deserialize<T>(json, JsonOptions) ?? throw new JsonException();
    private sealed record ToolResult(string Text, bool Applied = false, bool Rejected = false);
    private sealed class EmptyInput;
    private sealed class SearchInput { public required string Query { get; init; } }
    private sealed class BatchInput
    {
        public required Guid Version { get; init; }
        public required AddInput[] Additions { get; init; }
        public required UpdateInput[] Updates { get; init; }
    }
    private sealed class PlacementInput
    {
        public required double? Height { get; init; }
        public required double Azimuth { get; init; }
        public required double Tilt { get; init; }
        public required double Roll { get; init; }
        public LuminairePlacement ToPlacement() => new(Height, Azimuth, Tilt, Roll);
    }
    private sealed class ReferenceInput { public required Guid Version { get; init; } public required int Index { get; init; } }
    private sealed class AddInput
    {
        public required Guid ModelId { get; init; }
        public required float X { get; init; }
        public required float Y { get; init; }
        public required PlacementInput Placement { get; init; }
    }
    private sealed class UpdateInput
    {
        public required ReferenceInput Reference { get; init; }
        public required float X { get; init; }
        public required float Y { get; init; }
        public required PlacementInput Placement { get; init; }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _projectLifetime.Cancel();
            _projectLifetime.Dispose();
        }
    }
}
