using System.Collections.Concurrent;

namespace AuthBridge.Core.Services;

public class ConversationManager
{
    private readonly ConcurrentDictionary<string, ConversationInfo> _conversations = new();
    private readonly TimeSpan _conversationTimeout = TimeSpan.FromHours(1);

    public string? GetConversationId(string accountId, string sessionId)
    {
        var key = GetKey(accountId, sessionId);
        if (_conversations.TryGetValue(key, out var info))
        {
            if (DateTime.UtcNow - info.LastUsed > _conversationTimeout)
            {
                _conversations.TryRemove(key, out _);
                return null;
            }
            info.LastUsed = DateTime.UtcNow;
            return info.ConversationId;
        }
        return null;
    }

    public void SetConversationId(string accountId, string sessionId, string conversationId)
    {
        var key = GetKey(accountId, sessionId);
        _conversations[key] = new ConversationInfo
        {
            ConversationId = conversationId,
            LastUsed = DateTime.UtcNow
        };
    }

    public string? GetParentMessageId(string accountId, string sessionId)
    {
        var key = GetKey(accountId, sessionId);
        if (_conversations.TryGetValue(key, out var info))
        {
            return info.LastMessageId;
        }
        return null;
    }

    public void SetLastMessageId(string accountId, string sessionId, string messageId)
    {
        var key = GetKey(accountId, sessionId);
        if (_conversations.TryGetValue(key, out var info))
        {
            info.LastMessageId = messageId;
        }
    }

    public void ClearConversation(string accountId, string sessionId)
    {
        var key = GetKey(accountId, sessionId);
        _conversations.TryRemove(key, out _);
    }

    public void ClearExpiredConversations()
    {
        var expiredKeys = _conversations
            .Where(kvp => DateTime.UtcNow - kvp.Value.LastUsed > _conversationTimeout)
            .Select(kvp => kvp.Key)
            .ToList();

        foreach (var key in expiredKeys)
        {
            _conversations.TryRemove(key, out _);
        }
    }

    private static string GetKey(string accountId, string sessionId) => $"{accountId}:{sessionId}";

    private class ConversationInfo
    {
        public string ConversationId { get; set; } = "";
        public string? LastMessageId { get; set; }
        public DateTime LastUsed { get; set; }
    }
}
