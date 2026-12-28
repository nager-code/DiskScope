namespace DiskScope.Core.Scanning;

/// <summary>A path cannot be scanned at all, or not in the way that was tried. The message is meant for the user.</summary>
public sealed class ScanFailedException(string message, Exception? innerException = null) : Exception(message, innerException);
