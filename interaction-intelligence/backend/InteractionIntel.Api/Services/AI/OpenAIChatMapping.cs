using OpenAI.Chat;

namespace InteractionIntel.Api.Services;

/// <summary>Neutral <see cref="AiMessage"/>s → OpenAI SDK messages (shared by OpenAI and Azure OpenAI).</summary>
internal static class OpenAIChatMapping
{
    public static List<ChatMessage> ToOpenAI(IReadOnlyList<AiMessage> messages)
    {
        var result = new List<ChatMessage>(messages.Count);
        foreach (var m in messages)
        {
            switch (m.Role)
            {
                case "system":
                    result.Add(new SystemChatMessage(m.Text));
                    break;
                case "assistant":
                    result.Add(new AssistantChatMessage(m.Text));
                    break;
                default:
                    if (!m.HasImages)
                    {
                        result.Add(new UserChatMessage(m.Text));
                        break;
                    }
                    var parts = new List<ChatMessageContentPart>();
                    foreach (var p in m.Parts)
                    {
                        if (p.IsImage)
                            parts.Add(ChatMessageContentPart.CreateImagePart(BinaryData.FromBytes(p.Data!), p.MediaType ?? "image/jpeg"));
                        else if (!string.IsNullOrEmpty(p.Text))
                            parts.Add(ChatMessageContentPart.CreateTextPart(p.Text));
                    }
                    result.Add(new UserChatMessage(parts));
                    break;
            }
        }
        return result;
    }
}
