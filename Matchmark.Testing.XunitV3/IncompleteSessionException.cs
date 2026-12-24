namespace Matchmark.Testing.XunitV3;

/// <summary>A test's session ended without a complete report, and its class requires one.</summary>
public sealed class IncompleteSessionException(string message) : Exception(message);
