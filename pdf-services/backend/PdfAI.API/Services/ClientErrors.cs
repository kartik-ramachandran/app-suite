namespace PdfAI.API.Services;

/// <summary>
/// An exception whose message was written for the end user and is safe to
/// return in a response. Anything else is logged and replaced with a generic
/// message, because raw exception text leaks paths, SQL, hostnames and stack
/// details.
/// </summary>
public class UserFacingException : InvalidOperationException
{
    public UserFacingException(string message) : base(message) { }
    public UserFacingException(string message, Exception? inner) : base(message, inner) { }
}

public static class ClientErrors
{
    private const string BadFile = "That file couldn't be processed. It may be damaged, or not a kind this tool can read.";

    public static string Message(Exception ex) => Message(ex, BadFile);

    /// <summary>
    /// The text to put in an error response for <paramref name="ex"/>: its own
    /// message only when it was written for users (<see cref="UserFacingException"/>,
    /// or an <see cref="ArgumentException"/> raised by our validation), otherwise
    /// <paramref name="fallback"/>. Always log the exception separately.
    /// </summary>
    public static string Message(Exception ex, string fallback)
    {
        switch (ex)
        {
            case UserFacingException u:
                return u.Message;
            case System.Text.Json.JsonException j:
                return "The JSON could not be parsed: " + (j.Message.Length > 200 ? j.Message[..200] : j.Message);
            case TimeoutException:
                return "The operation took too long and was stopped. Try a smaller file.";
            case ArgumentException a when a.GetType() == typeof(ArgumentException) && !string.IsNullOrWhiteSpace(a.Message):
                // Strip the " (Parameter 'x')" suffix the runtime appends.
                var msg = a.Message;
                var p = msg.IndexOf(" (Parameter '", StringComparison.Ordinal);
                return p > 0 ? msg[..p] : msg;
            // PDFsharp, PdfPig and Poppler each say it their own way; the screens look for "password".
            case var _ when ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase):
                return "This PDF is protected with a password. Unlock it first, or check the password.";
            default:
                return fallback;
        }
    }
}
