namespace LinkManager2.Data;

/// <summary>A failure whose message is already one for the user, in their language.</summary>
public sealed class UserMessageException(string message) : Exception(message);
