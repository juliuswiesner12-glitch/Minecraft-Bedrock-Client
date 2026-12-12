using System.Net.Mail;
using System.Text.RegularExpressions;

namespace BedrockClient.Core.Accounts;

/// <summary>
/// Prüft Eingaben, bevor sie zum Server gehen.
/// </summary>
/// <remarks>
/// Das ist nur für schnelle Rückmeldung in der Oberfläche. Der Server muss dieselben Regeln
/// trotzdem selbst prüfen, denn einer App kann man nie blind vertrauen.
/// </remarks>
public static partial class AccountValidation
{
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;
    public const int MinUsernameLength = 3;
    public const int MaxUsernameLength = 16;

    /// <summary>Gibt eine Fehlermeldung zurück, oder <c>null</c>, wenn alles passt.</summary>
    public static string? ValidateUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return "Bitte gib einen Benutzernamen ein.";
        }

        if (username.Length is < MinUsernameLength or > MaxUsernameLength)
        {
            return $"Der Benutzername muss {MinUsernameLength} bis {MaxUsernameLength} Zeichen lang sein.";
        }

        return UsernamePattern().IsMatch(username)
            ? null
            : "Erlaubt sind nur Buchstaben (A–Z), Ziffern und Unterstriche.";
    }

    public static string? ValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "Bitte gib deine E-Mail-Adresse ein.";
        }

        var trimmed = email.Trim();
        return MailAddress.TryCreate(trimmed, out var parsed)
               && string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase)
               && parsed.Host.Contains('.', StringComparison.Ordinal)
            ? null
            : "Das sieht nicht nach einer gültigen E-Mail-Adresse aus.";
    }

    public static string? ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
        {
            return $"Das Passwort muss mindestens {MinPasswordLength} Zeichen lang sein.";
        }

        if (password.Length > MaxPasswordLength)
        {
            return $"Das Passwort darf höchstens {MaxPasswordLength} Zeichen lang sein.";
        }

        var hasLetter = password.Any(char.IsLetter);
        var hasDigit = password.Any(char.IsDigit);
        return hasLetter && hasDigit
            ? null
            : "Das Passwort braucht mindestens einen Buchstaben und eine Ziffer.";
    }

    /// <summary>Prüft alle Felder einer Registrierung und liefert die erste Fehlermeldung.</summary>
    public static string? Validate(RegisterRequest request) =>
        ValidateUsername(request.Username)
        ?? ValidateEmail(request.Email)
        ?? ValidatePassword(request.Password);

    [GeneratedRegex("^[A-Za-z0-9_]+$")]
    private static partial Regex UsernamePattern();
}
