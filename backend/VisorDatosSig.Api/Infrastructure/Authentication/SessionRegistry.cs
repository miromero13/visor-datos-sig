using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;

namespace VisorDatosSig.Api;

/// <summary>A server-side session. <see cref="Subject"/> is the local user id (water module) or <c>cuenta:{guid}</c> (Alerta Cruceña).</summary>
public sealed record AuthSession(string Subject, DateTimeOffset CreatedAt, DateTimeOffset LastActivityAt, DateTimeOffset ExpiresAt, bool Revoked);

public sealed class SessionRegistry(IConfiguration configuration)
{
    private readonly ConcurrentDictionary<string, AuthSession> sessions = new();
    private TimeSpan Inactivity => TimeSpan.FromMinutes(ReadPositive("Auth:InactivityMinutes", 30));
    public TimeSpan RefreshLifetime => TimeSpan.FromDays(ReadPositive("Auth:RefreshDays", 14));

    /// <summary>Session subject of a local (water module) user.</summary>
    public static string LocalSubject(int userId) => userId.ToString(CultureInfo.InvariantCulture);

    /// <summary>Session subject of an Alerta Cruceña account; never collides with a local user id.</summary>
    public static string CuentaSubject(Guid idCuenta) => "cuenta:" + idCuenta.ToString("D");

    public string Create(int userId) => Create(LocalSubject(userId));

    public string Create(string subject)
    {
        var now = DateTimeOffset.UtcNow;
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        sessions[id] = new AuthSession(subject, now, now, now.Add(RefreshLifetime), false);
        return id;
    }

    public bool ValidateAndTouch(string? id, int userId, out bool expired) => ValidateAndTouch(id, LocalSubject(userId), out expired);

    public bool ValidateAndTouch(string? id, string subject, out bool expired)
    {
        expired = false;
        if (string.IsNullOrEmpty(id) || !sessions.TryGetValue(id, out var session) || session.Subject != subject || session.Revoked) return false;
        var now = DateTimeOffset.UtcNow;
        if (now >= session.ExpiresAt || now - session.LastActivityAt >= Inactivity)
        {
            expired = true;
            sessions.TryUpdate(id, session with { Revoked = true }, session);
            return false;
        }
        return sessions.TryUpdate(id, session with { LastActivityAt = now }, session);
    }

    public DateTimeOffset Expiry(string id) => sessions.TryGetValue(id, out var session) ? session.ExpiresAt : DateTimeOffset.UtcNow;

    /// <summary>Revokes the session; true only when it was active (an already revoked or unknown session gives false).</summary>
    public bool Revoke(string? id)
    {
        if (string.IsNullOrEmpty(id) || !sessions.TryGetValue(id, out var session) || session.Revoked) return false;
        return sessions.TryUpdate(id, session with { Revoked = true }, session);
    }

    /// <summary>Revokes every session of <paramref name="subject"/> (account deletion). Returns how many were active.</summary>
    public int RevokeAll(string subject)
    {
        var revoked = 0;
        foreach (var (id, session) in sessions)
            if (session.Subject == subject && !session.Revoked && sessions.TryUpdate(id, session with { Revoked = true }, session)) revoked++;
        return revoked;
    }

    private int ReadPositive(string key, int fallback) => int.TryParse(configuration[key], out var value) && value > 0 ? value : fallback;
}
