using DigiByte.Pay.Api.Data;

namespace DigiByte.Pay.Api.Auth;

/// <summary>
/// Who may run the merchant map (specs/048 FR-035, research R10): accounts whose Digi-ID address is listed in
/// <c>DigiPay:OperatorAddresses</c> (comma-separated), signed in through the browser. API keys never count, not even an
/// operator's own. Nobody is an operator while the setting is empty.
/// </summary>
/// <remarks>Endpoints answer everyone else with an empty 404, the same as an address that doesn't exist.</remarks>
public sealed class OperatorGate(IConfiguration configuration)
{
    public const string SettingName = "DigiPay:OperatorAddresses";

    private readonly HashSet<string> _addresses = new(
        (configuration[SettingName] ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

    // A caller without a key kind signed in with Digi-ID (a dps_ token).
    public bool IsOperator(ApiCaller? caller) =>
        caller is { KeyKind: null, Merchant.DigiIdAddress: { Length: > 0 } address } && _addresses.Contains(address);

    /// <summary>The signed-in operator, or null for anyone else.</summary>
    public async Task<PayMerchant?> GetOperatorAsync(HttpRequest http, DigiPayDbContext db)
    {
        if (_addresses.Count == 0) return null;
        var caller = await MerchantAuthenticator.GetCallerAsync(http, db);
        return IsOperator(caller) ? caller!.Merchant : null;
    }
}
