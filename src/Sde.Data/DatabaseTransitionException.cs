namespace Sde.Data;

/// <summary>The database is changing. A queued edit must wait for it or be offered again after pairing.</summary>
public sealed class DatabaseTransitionException(string message = "SDE is moving or copying the database. Wait for it to finish before saving changes.")
	: InvalidOperationException(message);
