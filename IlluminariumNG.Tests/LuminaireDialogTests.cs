using System.Net;
using System.Text;
using System.Text.Json;
using IlluminariumNG.Adapters.Files;
using IlluminariumNG.Adapters.OpenAI;
using IlluminariumNG.Application;
using IlluminariumNG.Domain;
using NUnit.Framework;

namespace IlluminariumNG.Tests;

public class LuminaireDialogTests
{
    private static readonly string[] ExpectedConversation = ["Поставь светильник", "Какой?", "Первый"];
    private static readonly string[] NewProjectConversation = ["Новый проект"];

    [Test]
    public async Task ClarificationPreservesConversationAndInstructions()
    {
        var (session, _, _, model) = Setup();
        using (session)
        {
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("Какой?")));
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("Понятно")));
            Assert.That((await session.SendAsync("Поставь светильник")).Text, Is.EqualTo("Какой?"));
            await session.SendAsync("Первый");
            Assert.That(model.Instructions, Does.Contain("Уточняй"));
            Assert.That(model.History.Select(item => item.Text), Is.EqualTo(ExpectedConversation));
        }
    }

    [Test]
    public async Task ResetDiscardsLateResponseAndHistory()
    {
        var (session, scene, _, model) = Setup();
        using (session)
        {
            var delayed = new TaskCompletionSource<DialogReply>(TaskCreationOptions.RunContinuationsAsynchronously);
            model.Replies.Enqueue(_ => delayed.Task);
            var old = session.SendAsync("Старый проект");
            await session.ReplaceProjectAsync(() => scene.Replace(new Room(4, 4), []));
            delayed.SetResult(new DialogReply("Поздний ответ"));
            Assert.That((await old).Outcome, Is.EqualTo(DialogOutcome.Cancelled));
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("Ответ")));
            await session.SendAsync("Новый проект");
            Assert.That(model.History.Select(item => item.Text), Is.EqualTo(NewProjectConversation));
        }
    }

    [Test]
    public async Task OnlyOneTurnCanRunAtATime()
    {
        var (session, _, _, model) = Setup();
        using (session)
        {
            var delayed = new TaskCompletionSource<DialogReply>();
            model.Replies.Enqueue(_ => delayed.Task);
            var first = session.SendAsync("Первый");
            Assert.ThrowsAsync<InvalidOperationException>(async () => await session.SendAsync("Второй"));
            delayed.SetResult(new DialogReply("Ответ"));
            await first;
        }
    }

    [Test]
    public async Task ReadsSearchesAndAppliesOneUndoableBatch()
    {
        var (session, scene, catalog, model) = Setup();
        using (session)
        {
            var item = new CatalogModel(Guid.NewGuid(), "Модель", "Maker", Photometry.Sample);
            catalog.Add(item);
            var version = scene.SceneVersion;
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [Call("a", "read_scene", "{}"), Call("b", "search_models", /*lang=json,strict*/ "{\"query\":\"maker\"}")])));
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [Call("c", "apply_luminaires", Batch(version, item.Id))])));
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("Готово")));
            var result = await session.SendAsync("Поставь два");
            Assert.That(result.Outcome, Is.EqualTo(DialogOutcome.Completed));
            Assert.That(result.Applied, Is.True);
            Assert.That(scene.Lights, Has.Count.EqualTo(2));
            Assert.That(scene.TryUndo(), Is.True);
            Assert.That(scene.Lights, Is.Empty);
            Assert.That(model.History.Where(x => x.Role == "result").Select(x => x.CallId), Is.EqualTo((string[])["a", "b", "c"]));
            using var searchResult = JsonDocument.Parse(model.History.First(x => x.CallId == "b" && x.Role == "result").Text);
            Assert.That(searchResult.RootElement[0].GetProperty("name").GetString(), Is.EqualTo("Модель"));
        }
    }

    [Test]
    public async Task UpdatesOnlyReferencedLuminaire()
    {
        var (session, scene, _, model) = Setup();
        using (session)
        {
            scene.TryAddLight(Photometry.Sample, new(1, 1));
            scene.TryAddLight(Photometry.Sample, new(2, 2));
            var version = scene.SceneVersion;
            var update = JsonSerializer.Serialize(new
            {
                version,
                additions = Array.Empty<object>(),
                updates = new[] { new { reference = new { version, index = 0 }, x = 3, y = 4,
                    placement = new { height = (double?)2, azimuth = 45, tilt = 30, roll = 0 } } }
            });
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [Call("a", "apply_luminaires", update)])));
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("Готово")));
            var result = await session.SendAsync("Направь первый");
            Assert.That(result.Applied, Is.True);
            Assert.That(scene.Lights[0].Placement.Tilt, Is.EqualTo(30));
            Assert.That(scene.Lights[1].Position.X, Is.EqualTo(2));
            Assert.That(scene.TryUndo(), Is.True);
            Assert.That(scene.Lights[0].Position.X, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task RejectionsAndRepeatedEditNeverProduceFalseSuccess()
    {
        var (session, scene, catalog, model) = Setup();
        using (session)
        {
            var item = new CatalogModel(Guid.NewGuid(), "M", "", Photometry.Sample);
            catalog.Add(item);
            var batch = Batch(scene.SceneVersion, item.Id);
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [Call("a", "unknown", "{}"), Call("b", "read_scene", /*lang=json,strict*/ "{\"extra\":1}"), Call("c", "apply_luminaires", batch), Call("d", "apply_luminaires", batch)])));
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("Всё выполнено")));
            var result = await session.SendAsync("Добавь");
            Assert.That(result.Outcome, Is.EqualTo(DialogOutcome.Rejected));
            Assert.That(result.Applied, Is.True);
            Assert.That(result.Text, Does.Contain("Повторная"));
            Assert.That(scene.Lights, Has.Count.EqualTo(2));
            Assert.That(scene.TryUndo(), Is.True);
            Assert.That(scene.Lights, Is.Empty);
            Assert.That(model.History.First(x => x.CallId == "a" && x.Role == "result").Text, Does.Contain("Неизвестный"));
            Assert.That(model.History.First(x => x.CallId == "b" && x.Role == "result").Text, Does.Contain("Некорректные"));
        }
    }

    [Test]
    public async Task StaleSceneRejectsModelClaimOfSuccess()
    {
        var (session, scene, catalog, model) = Setup();
        using (session)
        {
            var item = new CatalogModel(Guid.NewGuid(), "M", "", Photometry.Sample);
            catalog.Add(item);
            var oldVersion = scene.SceneVersion;
            scene.TryAddLight(Photometry.Sample, new(3, 3));
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [Call("a", "apply_luminaires", Batch(oldVersion, item.Id))])));
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("Готово")));
            var result = await session.SendAsync("Измени");
            Assert.That(result.Outcome, Is.EqualTo(DialogOutcome.Rejected));
            Assert.That(result.Text, Does.Contain("устарел"));
            Assert.That(scene.Lights, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task InvalidBatchAndUnknownModelAreRejectedWithoutEdits()
    {
        var (session, scene, _, model) = Setup();
        using (session)
        {
            var unknown = Batch(scene.SceneVersion, Guid.NewGuid());
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [
                Call("a", "apply_luminaires", /*lang=json,strict*/ "{\"version\":\"bad\",\"additions\":[],\"updates\":[]}"),
                Call("b", "apply_luminaires", unknown)])));
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("Готово")));
            var result = await session.SendAsync("Добавь");
            Assert.That(result.Outcome, Is.EqualTo(DialogOutcome.Rejected));
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Text, Does.Contain("не найдена"));
            Assert.That(scene.Lights, Is.Empty);
            Assert.That(scene.CanUndo, Is.False);
            Assert.That(model.History.First(x => x.CallId == "a" && x.Role == "result").Text, Does.Contain("Некорректные"));
        }
    }

    [Test]
    public async Task DelayedApplyCannotModifyReplacementProject()
    {
        var dispatcher = new ManualDispatcher();
        var (session, scene, catalog, model) = Setup(dispatcher: dispatcher);
        using (session)
        {
            var item = new CatalogModel(Guid.NewGuid(), "M", "", Photometry.Sample);
            catalog.Add(item);
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [Call("old", "apply_luminaires", Batch(scene.SceneVersion, item.Id))])));
            var turn = session.SendAsync("Добавь");
            var replacement = session.ReplaceProjectAsync(() => scene.Replace(new Room(4, 4), []));
            dispatcher.Run(1);
            await replacement;
            dispatcher.Run(0);
            var result = await turn;
            Assert.That(result.Outcome, Is.EqualTo(DialogOutcome.Cancelled));
            Assert.That(result.Applied, Is.False);
            Assert.That(scene.Room.Width, Is.EqualTo(4));
            Assert.That(scene.Lights, Is.Empty);
        }
    }

    [Test]
    public async Task ChangeWhileWaitingForDispatcherMakesBatchStale()
    {
        var dispatcher = new PausedDispatcher();
        var (session, scene, catalog, model) = Setup(dispatcher: dispatcher);
        using (session)
        {
            var item = new CatalogModel(Guid.NewGuid(), "M", "", Photometry.Sample);
            catalog.Add(item);
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [Call("a", "apply_luminaires", Batch(scene.SceneVersion, item.Id))])));
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("Успех")));
            var turn = session.SendAsync("Добавь");
            await dispatcher.Ready.Task;
            scene.TryAddLight(Photometry.Sample, new(3, 3));
            dispatcher.Release();
            var result = await turn;
            Assert.That(result.Outcome, Is.EqualTo(DialogOutcome.Rejected));
            Assert.That(result.Text, Does.Contain("устарел"));
            Assert.That(scene.Lights, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task LimitCompletesRemainingCallIdsBeforeNextTurn()
    {
        var (session, _, _, model) = Setup(callLimit: 1);
        using (session)
        {
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [Call("a", "read_scene", "{}"), Call("b", "read_scene", "{}")])));
            var first = await session.SendAsync("Два вызова");
            Assert.That(first.Outcome, Is.EqualTo(DialogOutcome.LimitReached));
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("Ответ")));
            await session.SendAsync("Продолжи");
            Assert.That(model.History.Single(x => x.CallId == "b" && x.Role == "result").Text, Does.Contain("прерван"));
        }
    }

    [Test]
    public async Task FailureAfterApplyReportsApplied()
    {
        var (session, scene, catalog, model) = Setup();
        using (session)
        {
            var item = new CatalogModel(Guid.NewGuid(), "M", "", Photometry.Sample);
            catalog.Add(item);
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [Call("a", "apply_luminaires", Batch(scene.SceneVersion, item.Id))])));
            model.Replies.Enqueue(_ => throw new HttpRequestException("secret"));
            var result = await session.SendAsync("Добавь");
            Assert.That(result.Outcome, Is.EqualTo(DialogOutcome.Failed));
            Assert.That(result.Applied, Is.True);
            Assert.That(result.Text, Does.Not.Contain("secret"));
            Assert.That(scene.Lights, Has.Count.EqualTo(2));
        }
    }

    [Test]
    public async Task CancelBeforeDispatcherDoesNotApply()
    {
        var dispatcher = new PausedDispatcher();
        var (session, scene, catalog, model) = Setup(dispatcher: dispatcher);
        using (session)
        using (var cancellation = new CancellationTokenSource())
        {
            var item = new CatalogModel(Guid.NewGuid(), "M", "", Photometry.Sample);
            catalog.Add(item);
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [Call("a", "apply_luminaires", Batch(scene.SceneVersion, item.Id))])));
            var turn = session.SendAsync("Добавь", cancellation.Token);
            await dispatcher.Ready.Task;
            cancellation.Cancel();
            dispatcher.Release();
            var result = await turn;
            Assert.That(result.Outcome, Is.EqualTo(DialogOutcome.Cancelled));
            Assert.That(result.Applied, Is.False);
            Assert.That(scene.Lights, Is.Empty);
        }
    }

    [Test]
    public async Task CancelAfterApplyReportsApplied()
    {
        var (session, scene, catalog, model) = Setup();
        using (session)
        using (var cancellation = new CancellationTokenSource())
        {
            var item = new CatalogModel(Guid.NewGuid(), "M", "", Photometry.Sample);
            catalog.Add(item);
            model.Replies.Enqueue(_ => Task.FromResult(new DialogReply("", [Call("a", "apply_luminaires", Batch(scene.SceneVersion, item.Id))])));
            model.Replies.Enqueue(_ =>
            {
                cancellation.Cancel();
                throw new OperationCanceledException();
            });
            var result = await session.SendAsync("Добавь", cancellation.Token);
            Assert.That(result.Outcome, Is.EqualTo(DialogOutcome.Cancelled));
            Assert.That(result.Applied, Is.True);
            Assert.That(scene.Lights, Has.Count.EqualTo(2));
        }
    }

    [Test]
    public async Task TimeoutEndsWaitingModel()
    {
        var (session, _, _, model) = Setup(timeout: TimeSpan.FromMilliseconds(50));
        using (session)
        {
            model.Replies.Enqueue(async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return new DialogReply("");
            });
            Assert.That((await session.SendAsync("Жду")).Outcome, Is.EqualTo(DialogOutcome.TimedOut));
        }
    }

    [Test]
    public async Task OpenAiAdapterReplaysCallsAndSanitizesHttpErrors()
    {
        var handler = new RecordingHandler();
        handler.Responses.Enqueue(/*lang=json,strict*/ """{"status":"completed","output":[{"type":"function_call","call_id":"call_1","name":"read_scene","arguments":"{}"}]}""");
        handler.Responses.Enqueue(/*lang=json,strict*/ """{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"Готово"}]}]}""");
        using var client = new HttpClient(handler);
        var adapter = new OpenAiDialogModel(client, "secret-key", "test-model");
        var first = await adapter.ReplyAsync("инструкция", [new("user", "Привет")], CancellationToken.None);
        Assert.That(first.Calls!.Single().Id, Is.EqualTo("call_1"));
        var second = await adapter.ReplyAsync("инструкция", [new("user", "Привет"), new("raw", "", Raw: first.Output![0]), new("result", "{}", "call_1")], CancellationToken.None);
        Assert.That(second.Text, Is.EqualTo("Готово"));
        using var sent = JsonDocument.Parse(handler.Requests[1]);
        Assert.That(sent.RootElement.GetProperty("input")[2].GetProperty("call_id").GetString(), Is.EqualTo("call_1"));
        Assert.That(handler.Requests[0], Does.Not.Contain("secret-key"));
        handler.Error = true;
        var error = Assert.ThrowsAsync<DialogModelException>(async () => await adapter.ReplyAsync("", [], CancellationToken.None));
        Assert.That(error!.Message, Does.Not.Contain("secret-key"));
    }

    [Test]
    public async Task OpenAiAdapterPreservesMultipleCallsAndSchemas()
    {
        var handler = new RecordingHandler();
        handler.Responses.Enqueue(/*lang=json,strict*/ """{"status":"completed","output":[{"type":"function_call","call_id":"one","name":"read_scene","arguments":"{}"},{"type":"function_call","call_id":"two","name":"search_models","arguments":"{\"query\":\"\"}"}]}""");
        using var client = new HttpClient(handler);
        var adapter = new OpenAiDialogModel(client, "key", "model");
        var reply = await adapter.ReplyAsync("", [new("user", "test")], CancellationToken.None);
        Assert.That(reply.Calls!.Select(call => call.Id), Is.EqualTo((string[])["one", "two"]));
        using var request = JsonDocument.Parse(handler.Requests.Single());
        var tools = request.RootElement.GetProperty("tools");
        Assert.That(tools.GetArrayLength(), Is.EqualTo(3));
        Assert.That(tools[2].GetProperty("parameters").GetProperty("required").GetArrayLength(), Is.EqualTo(3));
        Assert.That(request.RootElement.GetProperty("store").GetBoolean(), Is.False);
    }

    [Test]
    public async Task ApiKeyDoesNotEnterHistoryOrSavedProject()
    {
        const string key = "secret-key-example";
        var handler = new RecordingHandler();
        handler.Responses.Enqueue(/*lang=json,strict*/ """{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"Здравствуйте"}]}]}""");
        handler.Responses.Enqueue(/*lang=json,strict*/ """{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"Да"}]}]}""");
        using var client = new HttpClient(handler);
        var scene = new EditorScene(new Room(8, 6), []);
        using var session = new LuminaireDialogSession(new OpenAiDialogModel(client, key, "model"),
            new AgentLuminaireOperations(scene, new MemoryCatalog()), new ImmediateDispatcher());
        await session.SendAsync("Привет");
        await session.SendAsync("Дальше");
        Assert.That(handler.Requests[1], Does.Not.Contain(key));
        using var saved = new MemoryStream();
        await JsonProjectFile.WriteAsync(saved, scene.SnapshotProject());
        Assert.That(Encoding.UTF8.GetString(saved.ToArray()), Does.Not.Contain(key));
    }

    [Test]
    public async Task MissingKeyInSessionReportsReasonAndLeavesSceneUnchanged()
    {
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var scene = new EditorScene(new Room(8, 6), []);
        using var session = new LuminaireDialogSession(new OpenAiDialogModel(client, null, "model"),
            new AgentLuminaireOperations(scene, new MemoryCatalog()), new ImmediateDispatcher());
        var result = await session.SendAsync("Размести");
        Assert.That(result.Outcome, Is.EqualTo(DialogOutcome.Failed));
        Assert.That(result.Text, Does.Contain("ключ"));
        Assert.That(scene.Lights, Is.Empty);
        Assert.That(scene.CanUndo, Is.False);
        Assert.That(handler.Requests, Is.Empty);
    }

    [TestCase(/*lang=json,strict*/ """{"status":"incomplete","output":[]}""")]
    [TestCase(/*lang=json,strict*/ """{"status":"completed","output":[{"type":"function_call","name":"read_scene","arguments":"{}"}]}""")]
    public void OpenAiAdapterRejectsIncompleteOrInvalidOutput(string response)
    {
        var handler = new RecordingHandler();
        handler.Responses.Enqueue(response);
        using var client = new HttpClient(handler);
        var adapter = new OpenAiDialogModel(client, "key", "model");
        Assert.CatchAsync<Exception>(async () => await adapter.ReplyAsync("", [], CancellationToken.None));
    }

    [Test]
    public void MissingApiKeyIsRejectedBeforeSending()
    {
        var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        var adapter = new OpenAiDialogModel(client, null, "model");
        Assert.ThrowsAsync<DialogModelException>(async () => await adapter.ReplyAsync("", [], CancellationToken.None));
        Assert.That(handler.Requests, Is.Empty);
    }

    private static DialogToolCall Call(string id, string name, string arguments) => new(id, name, arguments);
    private static string Batch(Guid version, Guid model) => JsonSerializer.Serialize(new
    {
        version,
        additions = new[]
        {
            new { modelId = model, x = 1, y = 1, placement = new { height = (double?)null, azimuth = 0, tilt = 0, roll = 0 } },
            new { modelId = model, x = 2, y = 2, placement = new { height = (double?)2, azimuth = 45, tilt = 30, roll = 0 } }
        },
        updates = Array.Empty<object>()
    });

    private static (LuminaireDialogSession Session, EditorScene Scene, MemoryCatalog Catalog, FakeModel Model) Setup(
        int callLimit = 20, ISceneDispatcher? dispatcher = null, TimeSpan? timeout = null)
    {
        var scene = new EditorScene(new Room(8, 6), []);
        var catalog = new MemoryCatalog();
        var model = new FakeModel();
        return (new LuminaireDialogSession(model, new AgentLuminaireOperations(scene, catalog), dispatcher ?? new ImmediateDispatcher(), timeout, callLimit), scene, catalog, model);
    }

    private sealed class FakeModel : IDialogModel
    {
        public string Instructions { get; private set; } = "";
        public IReadOnlyList<DialogMessage> History { get; private set; } = [];
        public Queue<Func<CancellationToken, Task<DialogReply>>> Replies { get; } = new();
        public Task<DialogReply> ReplyAsync(string instructions, IReadOnlyList<DialogMessage> history, CancellationToken cancellation)
        {
            Instructions = instructions;
            History = history;
            return Replies.Dequeue()(cancellation);
        }
    }

    private sealed class MemoryCatalog : ILuminaireCatalogStore
    {
        private readonly List<CatalogModel> _models = [];
        public IReadOnlyList<CatalogModel> Load() => [.. _models];
        public void Add(CatalogModel model) => _models.Add(model);
    }
    private sealed class ImmediateDispatcher : ISceneDispatcher
    {
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }
    private sealed class PausedDispatcher : ISceneDispatcher
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Release() => _release.TrySetResult();
        public async Task<T> InvokeAsync<T>(Func<T> action)
        {
            Ready.TrySetResult();
            await _release.Task;
            return action();
        }
    }
    private sealed class ManualDispatcher : ISceneDispatcher
    {
        private readonly List<Action> _queued = [];
        public Task<T> InvokeAsync<T>(Func<T> action)
        {
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _queued.Add(() =>
            {
                try
                {
                    result.SetResult(action());
                }
                catch (Exception exception)
                {
                    result.SetException(exception);
                }
            });
            return result.Task;
        }
        public void Run(int index)
        {
            var action = _queued[index];
            _queued.RemoveAt(index);
            action();
        }
    }
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public Queue<string> Responses { get; } = new();
        public List<string> Requests { get; } = [];
        public bool Error { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return Error ? new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("secret-key") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Responses.Dequeue(), Encoding.UTF8, "application/json") };
        }
    }
}
