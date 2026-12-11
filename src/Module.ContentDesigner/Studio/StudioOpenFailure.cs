namespace soft.square.net.Module.ContentDesigner.Studio;

/// <summary>Why the studio could not open a post (the first read of its workspace failed): the page says it, with a way back.</summary>
public enum StudioOpenFailure
{
    /// <summary>The post opened, or has not been asked for yet.</summary>
    None,

    /// <summary>404: the post does not exist, or the user may not see it (the server does not tell them apart).</summary>
    NotFound,

    /// <summary>403: the post exists but the user's account has no right to open it.</summary>
    Forbidden,

    /// <summary>Anything else (the gateway is down, a server error): the error text says what.</summary>
    Other
}
