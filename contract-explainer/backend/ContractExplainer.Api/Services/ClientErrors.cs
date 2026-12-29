namespace ContractExplainer.Api.Services;

/// <summary>
/// An exception whose message was written for the end user and is safe to
/// return in a response. Anything else is logged and replaced with a generic
/// message, because raw exception text leaks paths, SQL, hostnames and stack
/// details.
/// </summary>
public class UserFacingException : InvalidOperationException
{
    public UserFacingException(string message) : base(message) { }
    public UserFacingException(string message, Exception inner) : base(message, inner) { }
}
