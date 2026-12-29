using System;

namespace Gml.Client.Helpers;

/// <summary>
/// Thrown when the backend rejects the user's access token (HTTP 401/403).
/// Inherits <see cref="UnauthorizedAccessException"/> for backward compatibility.
/// </summary>
public class GmlUnauthorizedException : UnauthorizedAccessException
{
    public GmlUnauthorizedException()
        : base("Сессия истекла. Войдите в аккаунт заново.")
    {
    }
}
