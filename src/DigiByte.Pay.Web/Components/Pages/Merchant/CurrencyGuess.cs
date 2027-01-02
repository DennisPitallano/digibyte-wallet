namespace DigiByte.Pay.Web.Components.Pages.Merchant;

/// <summary>
/// The currency a merchant most likely prices in, from the browser's time zone. Only a first suggestion: the payment page
/// asks before it is kept. The browser's language isn't used, as many people outside the US browse in American English.
/// </summary>
public static class CurrencyGuess
{
    // Time zones by the currency of the place they are named after, only for currencies the wallet knows.
    private static readonly Dictionary<string, string> ByZone = Build(new()
    {
        ["USD"] = "America/New_York America/Detroit America/Chicago America/Denver America/Boise America/Phoenix America/Los_Angeles America/Anchorage America/Juneau America/Menominee America/Puerto_Rico America/Panama America/Guayaquil America/El_Salvador Pacific/Honolulu Pacific/Guam",
        ["EUR"] = "Europe/Amsterdam Europe/Andorra Europe/Athens Europe/Berlin Europe/Bratislava Europe/Brussels Europe/Busingen Europe/Dublin Europe/Helsinki Europe/Lisbon Europe/Ljubljana Europe/Luxembourg Europe/Madrid Europe/Malta Europe/Monaco Europe/Paris Europe/Podgorica Europe/Riga Europe/Rome Europe/San_Marino Europe/Tallinn Europe/Vatican Europe/Vienna Europe/Vilnius Europe/Zagreb Asia/Nicosia Atlantic/Canary Atlantic/Madeira Atlantic/Azores Africa/Ceuta",
        ["GBP"] = "Europe/London Europe/Belfast Europe/Jersey Europe/Guernsey Europe/Isle_of_Man",
        ["CHF"] = "Europe/Zurich Europe/Vaduz", ["SEK"] = "Europe/Stockholm", ["NOK"] = "Europe/Oslo Arctic/Longyearbyen",
        ["DKK"] = "Europe/Copenhagen Atlantic/Faroe", ["PLN"] = "Europe/Warsaw", ["TRY"] = "Europe/Istanbul Asia/Istanbul",
        ["PHP"] = "Asia/Manila", ["JPY"] = "Asia/Tokyo", ["CNY"] = "Asia/Shanghai Asia/Urumqi", ["HKD"] = "Asia/Hong_Kong",
        ["TWD"] = "Asia/Taipei", ["KRW"] = "Asia/Seoul", ["SGD"] = "Asia/Singapore", ["MYR"] = "Asia/Kuala_Lumpur Asia/Kuching",
        ["THB"] = "Asia/Bangkok", ["IDR"] = "Asia/Jakarta Asia/Makassar Asia/Jayapura Asia/Pontianak", ["VND"] = "Asia/Ho_Chi_Minh Asia/Saigon",
        ["MMK"] = "Asia/Yangon Asia/Rangoon", ["INR"] = "Asia/Kolkata Asia/Calcutta", ["PKR"] = "Asia/Karachi", ["BDT"] = "Asia/Dhaka",
        ["LKR"] = "Asia/Colombo", ["NPR"] = "Asia/Kathmandu Asia/Katmandu", ["KZT"] = "Asia/Almaty Asia/Aqtau Asia/Aqtobe Asia/Atyrau Asia/Oral Asia/Qostanay Asia/Qyzylorda",
        ["AED"] = "Asia/Dubai", ["SAR"] = "Asia/Riyadh", ["QAR"] = "Asia/Qatar", ["KWD"] = "Asia/Kuwait", ["BHD"] = "Asia/Bahrain", ["ILS"] = "Asia/Jerusalem",
        ["NGN"] = "Africa/Lagos", ["ZAR"] = "Africa/Johannesburg", ["KES"] = "Africa/Nairobi", ["GHS"] = "Africa/Accra", ["EGP"] = "Africa/Cairo",
        ["MAD"] = "Africa/Casablanca", ["TZS"] = "Africa/Dar_es_Salaam", ["UGX"] = "Africa/Kampala", ["ETB"] = "Africa/Addis_Ababa", ["RWF"] = "Africa/Kigali",
        ["ZMW"] = "Africa/Lusaka", ["XOF"] = "Africa/Abidjan Africa/Dakar Africa/Bamako Africa/Ouagadougou Africa/Lome Africa/Porto-Novo Africa/Niamey Africa/Bissau",
        ["XAF"] = "Africa/Douala Africa/Libreville Africa/Brazzaville Africa/Ndjamena Africa/Bangui Africa/Malabo", ["DZD"] = "Africa/Algiers", ["TND"] = "Africa/Tunis",
        ["BWP"] = "Africa/Gaborone", ["MUR"] = "Indian/Mauritius",
        ["CAD"] = "America/Toronto America/Vancouver America/Edmonton America/Winnipeg America/Halifax America/St_Johns America/Regina America/Montreal America/Moncton America/Whitehorse America/Yellowknife America/Iqaluit",
        ["BRL"] = "America/Sao_Paulo America/Bahia America/Fortaleza America/Recife America/Manaus America/Belem America/Cuiaba America/Campo_Grande America/Porto_Velho America/Rio_Branco America/Maceio America/Araguaina America/Boa_Vista America/Santarem",
        ["MXN"] = "America/Mexico_City America/Monterrey America/Tijuana America/Cancun America/Merida America/Chihuahua America/Hermosillo America/Mazatlan America/Ciudad_Juarez America/Matamoros",
        ["DOP"] = "America/Santo_Domingo", ["COP"] = "America/Bogota", ["ARS"] = "America/Buenos_Aires", ["CLP"] = "America/Santiago America/Punta_Arenas",
        ["PEN"] = "America/Lima", ["UYU"] = "America/Montevideo", ["BOB"] = "America/La_Paz", ["PYG"] = "America/Asuncion", ["VES"] = "America/Caracas",
        ["CRC"] = "America/Costa_Rica", ["GTQ"] = "America/Guatemala", ["HNL"] = "America/Tegucigalpa", ["NIO"] = "America/Managua", ["CUP"] = "America/Havana",
        ["AUD"] = "Australia/Sydney Australia/Melbourne Australia/Brisbane Australia/Perth Australia/Adelaide Australia/Hobart Australia/Darwin Australia/Canberra Australia/Broken_Hill",
        ["NZD"] = "Pacific/Auckland Pacific/Chatham",
    });

    private static Dictionary<string, string> Build(Dictionary<string, string> zones) =>
        zones.SelectMany(z => z.Value.Split(' ').Select(id => (id, code: z.Key))).ToDictionary(x => x.id, x => x.code, StringComparer.OrdinalIgnoreCase);

    /// <summary>The currency codes that can be suggested.</summary>
    public static IEnumerable<string> Currencies => ByZone.Values.Distinct();

    /// <summary>"Asia/Manila" gives PHP; null when the zone doesn't point to one currency.</summary>
    public static string? FromTimeZone(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId)) return null;
        if (ByZone.TryGetValue(zoneId, out var code)) return code;
        // Zones of one country with their own subfolder.
        if (zoneId.StartsWith("America/Argentina/", StringComparison.OrdinalIgnoreCase)) return "ARS";
        if (zoneId.StartsWith("America/Indiana/", StringComparison.OrdinalIgnoreCase)
            || zoneId.StartsWith("America/Kentucky/", StringComparison.OrdinalIgnoreCase)
            || zoneId.StartsWith("America/North_Dakota/", StringComparison.OrdinalIgnoreCase)
            || zoneId.StartsWith("US/", StringComparison.OrdinalIgnoreCase)) return "USD";
        return null;
    }
}
