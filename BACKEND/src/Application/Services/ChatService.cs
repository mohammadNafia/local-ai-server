using LocalAiServer.Application.Abstractions;
using LocalAiServer.Domain.Chat;

namespace LocalAiServer.Application.Services;

public sealed record ChatInput(string? ConversationId, string Message, int? MaxTokens, double? Temperature);

/// <summary>
/// Conversations for one device: new chat, continue, clear, history, delete. Each conversation belongs to the device that created it; a
/// request for another device's conversation is answered as "not found", so ids cannot be probed.
/// <para>Every request is sent as: one system message (host instructions + the real current date/time) + the history trimmed to the
/// context window + the new user message.</para>
/// </summary>
public sealed class ChatService(IConversationRepository conversations, InferencePipeline pipeline, RuntimeCoordinator coordinator, SettingsService settings,
    IClock clock, ITokenService tokens)
{
    public const int HistoryLoadLimit = 200;

    public Task<IReadOnlyList<Conversation>> ListAsync(string deviceId, CancellationToken ct) => conversations.ListByDeviceAsync(deviceId, 100, ct);

    public async Task<(Conversation Conversation, IReadOnlyList<ChatMessage> Messages)> GetAsync(string deviceId, string id, CancellationToken ct)
    {
        var c = await OwnedAsync(deviceId, id, ct);
        return (c, await conversations.GetMessagesAsync(c.Id, HistoryLoadLimit, ct));
    }

    public async Task<Conversation> CreateAsync(string deviceId, string? title, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var c = new Conversation(tokens.NewId("conv"), deviceId, string.IsNullOrWhiteSpace(title) ? "New chat" : Conversation.TitleFrom(title), null, now, now);
        await conversations.AddAsync(c, ct);
        return c;
    }

    public async Task ClearAsync(string deviceId, string id, CancellationToken ct)
    {
        var c = await OwnedAsync(deviceId, id, ct);
        await conversations.ClearMessagesAsync(c.Id, ct);
    }

    public async Task DeleteAsync(string deviceId, string id, CancellationToken ct)
    {
        var c = await OwnedAsync(deviceId, id, ct);
        await conversations.DeleteAsync(c.Id, ct);
    }

    /// <summary>Validates the input and returns the event stream of one chat turn (see <see cref="ChatEvent"/>).</summary>
    public async Task<IAsyncEnumerable<ChatEvent>> SendAsync(string deviceId, string source, ChatInput input, CancellationToken ct)
    {
        var message = (input.Message ?? string.Empty).Trim();
        if (message.Length == 0) throw new AppException(FriendlyErrors.ValidationFailed, "Type a message first.");
        if (message.Length > ChatMessage.MaxUserMessageChars)
            throw new AppException(FriendlyErrors.ValidationFailed, $"The message is too long (at most {ChatMessage.MaxUserMessageChars} characters).");
        if (input.Temperature is < 0 or > 2) throw new AppException(FriendlyErrors.ValidationFailed, "Temperature must be between 0 and 2.");
        if (input.MaxTokens is < 1) throw new AppException(FriendlyErrors.ValidationFailed, "max_tokens must be positive.");

        await coordinator.PreflightAsync(ct); // no model / AI stopped: fail before anything is saved
        var s = await settings.GetAsync(ct);
        var now = clock.UtcNow;
        Conversation conversation;
        if (string.IsNullOrEmpty(input.ConversationId))
        {
            conversation = new Conversation(tokens.NewId("conv"), deviceId, Conversation.TitleFrom(message), s.ActiveModelId, now, now);
            await conversations.AddAsync(conversation, ct);
        }
        else
        {
            conversation = await OwnedAsync(deviceId, input.ConversationId, ct);
            if (conversation.Title == "New chat")
                conversation = new Conversation(conversation.Id, deviceId, Conversation.TitleFrom(message), conversation.ModelId, conversation.CreatedAt, now);
        }

        var history = (await conversations.GetMessagesAsync(conversation.Id, HistoryLoadLimit, ct)).ToList();
        var user = new ChatMessage(ChatRole.User, message, now);
        await conversations.AddMessageAsync(conversation.Id, user, ct);
        history.Add(user);
        conversation.Touch(now, s.ActiveModelId);
        await conversations.UpdateAsync(conversation, ct);

        var system = new ChatMessage(ChatRole.System, RuntimeContextBuilder.SystemMessage(clock, s), now);
        var replyTokens = Math.Min(input.MaxTokens ?? s.MaxReplyTokens, s.MaxReplyTokens);
        var prompt = ContextWindow.Fit(system, history, s.ContextTokens, replyTokens)
            .Select(m => new InferenceMessage(m.Role.ToString().ToLowerInvariant(), m.Content)).ToList();

        var conversationId = conversation.Id;
        return pipeline.RunAsync(new InferencePipeline.Request(deviceId, source, prompt, replyTokens, input.Temperature, ConversationId: conversationId),
            async (text, complete) =>
            {
                await conversations.AddMessageAsync(conversationId,
                    new ChatMessage(ChatRole.Assistant, text, clock.UtcNow, complete ? ChatMessage.StatusComplete : ChatMessage.StatusPartial), CancellationToken.None);
                var c = await conversations.FindAsync(conversationId, CancellationToken.None);
                if (c is not null)
                {
                    c.Touch(clock.UtcNow, null);
                    await conversations.UpdateAsync(c, CancellationToken.None);
                }
            }, ct);
    }

    private async Task<Conversation> OwnedAsync(string deviceId, string id, CancellationToken ct)
    {
        var c = await conversations.FindAsync(id, ct);
        if (c is null || !c.IsOwnedBy(deviceId)) throw new AppException(FriendlyErrors.NotFound);
        return c;
    }
}
