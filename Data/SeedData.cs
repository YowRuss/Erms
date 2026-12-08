using Erms.Models.Entities;

namespace Erms.Data;

/// <summary>
/// Static reference rows written into the InitialCreate migration via HasData.
/// Ids are fixed; append new rows at the end so existing Ids never shift.
/// </summary>
internal static class SeedData
{
    private static readonly DateTime SeedTimestamp = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static LeaveCreditSetting[] LeaveCreditSettings =>
    [
        new()
        {
            Id = 1,
            MonthlyVlAccrual = 1.25m,
            MonthlySlAccrual = 1.25m,
            SeminarHourRate = 0.125m,
            LastAccrualPeriod = null,
            UpdatedAt = SeedTimestamp,
        },
    ];

    public static AnnouncementType[] AnnouncementTypes =>
    [
        new() { Id = 1, Name = "General", Color = "slate" },
        new() { Id = 2, Name = "Memorandum", Color = "blue" },
        new() { Id = 3, Name = "Advisory", Color = "amber" },
        new() { Id = 4, Name = "Event", Color = "emerald" },
        new() { Id = 5, Name = "Urgent", Color = "rose" },
    ];

    public static EventType[] EventTypes =>
    [
        new() { Id = 1, Name = "Seminar / Training", Color = "indigo" },
        new() { Id = 2, Name = "Meeting", Color = "slate" },
        new() { Id = 3, Name = "School Activity", Color = "emerald" },
        new() { Id = 4, Name = "Program / Ceremony", Color = "amber" },
        new() { Id = 5, Name = "Sports / Wellness", Color = "sky" },
    ];

    private static readonly (string Name, string Iso)[] CountryList =
    [
        ("Afghanistan", "AF"), ("Albania", "AL"), ("Algeria", "DZ"), ("Andorra", "AD"), ("Angola", "AO"),
        ("Antigua and Barbuda", "AG"), ("Argentina", "AR"), ("Armenia", "AM"), ("Australia", "AU"), ("Austria", "AT"),
        ("Azerbaijan", "AZ"), ("Bahamas", "BS"), ("Bahrain", "BH"), ("Bangladesh", "BD"), ("Barbados", "BB"),
        ("Belarus", "BY"), ("Belgium", "BE"), ("Belize", "BZ"), ("Benin", "BJ"), ("Bhutan", "BT"),
        ("Bolivia", "BO"), ("Bosnia and Herzegovina", "BA"), ("Botswana", "BW"), ("Brazil", "BR"), ("Brunei", "BN"),
        ("Bulgaria", "BG"), ("Burkina Faso", "BF"), ("Burundi", "BI"), ("Cabo Verde", "CV"), ("Cambodia", "KH"),
        ("Cameroon", "CM"), ("Canada", "CA"), ("Central African Republic", "CF"), ("Chad", "TD"), ("Chile", "CL"),
        ("China", "CN"), ("Colombia", "CO"), ("Comoros", "KM"), ("Congo", "CG"), ("Costa Rica", "CR"),
        ("Côte d'Ivoire", "CI"), ("Croatia", "HR"), ("Cuba", "CU"), ("Cyprus", "CY"), ("Czechia", "CZ"),
        ("Democratic Republic of the Congo", "CD"), ("Denmark", "DK"), ("Djibouti", "DJ"), ("Dominica", "DM"), ("Dominican Republic", "DO"),
        ("Ecuador", "EC"), ("Egypt", "EG"), ("El Salvador", "SV"), ("Equatorial Guinea", "GQ"), ("Eritrea", "ER"),
        ("Estonia", "EE"), ("Eswatini", "SZ"), ("Ethiopia", "ET"), ("Fiji", "FJ"), ("Finland", "FI"),
        ("France", "FR"), ("Gabon", "GA"), ("Gambia", "GM"), ("Georgia", "GE"), ("Germany", "DE"),
        ("Ghana", "GH"), ("Greece", "GR"), ("Grenada", "GD"), ("Guatemala", "GT"), ("Guinea", "GN"),
        ("Guinea-Bissau", "GW"), ("Guyana", "GY"), ("Haiti", "HT"), ("Holy See", "VA"), ("Honduras", "HN"),
        ("Hong Kong", "HK"), ("Hungary", "HU"), ("Iceland", "IS"), ("India", "IN"), ("Indonesia", "ID"),
        ("Iran", "IR"), ("Iraq", "IQ"), ("Ireland", "IE"), ("Israel", "IL"), ("Italy", "IT"),
        ("Jamaica", "JM"), ("Japan", "JP"), ("Jordan", "JO"), ("Kazakhstan", "KZ"), ("Kenya", "KE"),
        ("Kiribati", "KI"), ("Kuwait", "KW"), ("Kyrgyzstan", "KG"), ("Laos", "LA"), ("Latvia", "LV"),
        ("Lebanon", "LB"), ("Lesotho", "LS"), ("Liberia", "LR"), ("Libya", "LY"), ("Liechtenstein", "LI"),
        ("Lithuania", "LT"), ("Luxembourg", "LU"), ("Macao", "MO"), ("Madagascar", "MG"), ("Malawi", "MW"),
        ("Malaysia", "MY"), ("Maldives", "MV"), ("Mali", "ML"), ("Malta", "MT"), ("Marshall Islands", "MH"),
        ("Mauritania", "MR"), ("Mauritius", "MU"), ("Mexico", "MX"), ("Micronesia", "FM"), ("Moldova", "MD"),
        ("Monaco", "MC"), ("Mongolia", "MN"), ("Montenegro", "ME"), ("Morocco", "MA"), ("Mozambique", "MZ"),
        ("Myanmar", "MM"), ("Namibia", "NA"), ("Nauru", "NR"), ("Nepal", "NP"), ("Netherlands", "NL"),
        ("New Zealand", "NZ"), ("Nicaragua", "NI"), ("Niger", "NE"), ("Nigeria", "NG"), ("North Korea", "KP"),
        ("North Macedonia", "MK"), ("Norway", "NO"), ("Oman", "OM"), ("Pakistan", "PK"), ("Palau", "PW"),
        ("Palestine", "PS"), ("Panama", "PA"), ("Papua New Guinea", "PG"), ("Paraguay", "PY"), ("Peru", "PE"),
        ("Philippines", "PH"), ("Poland", "PL"), ("Portugal", "PT"), ("Qatar", "QA"), ("Romania", "RO"),
        ("Russia", "RU"), ("Rwanda", "RW"), ("Saint Kitts and Nevis", "KN"), ("Saint Lucia", "LC"), ("Saint Vincent and the Grenadines", "VC"),
        ("Samoa", "WS"), ("San Marino", "SM"), ("Sao Tome and Principe", "ST"), ("Saudi Arabia", "SA"), ("Senegal", "SN"),
        ("Serbia", "RS"), ("Seychelles", "SC"), ("Sierra Leone", "SL"), ("Singapore", "SG"), ("Slovakia", "SK"),
        ("Slovenia", "SI"), ("Solomon Islands", "SB"), ("Somalia", "SO"), ("South Africa", "ZA"), ("South Korea", "KR"),
        ("South Sudan", "SS"), ("Spain", "ES"), ("Sri Lanka", "LK"), ("Sudan", "SD"), ("Suriname", "SR"),
        ("Sweden", "SE"), ("Switzerland", "CH"), ("Syria", "SY"), ("Taiwan", "TW"), ("Tajikistan", "TJ"),
        ("Tanzania", "TZ"), ("Thailand", "TH"), ("Timor-Leste", "TL"), ("Togo", "TG"), ("Tonga", "TO"),
        ("Trinidad and Tobago", "TT"), ("Tunisia", "TN"), ("Türkiye", "TR"), ("Turkmenistan", "TM"), ("Tuvalu", "TV"),
        ("Uganda", "UG"), ("Ukraine", "UA"), ("United Arab Emirates", "AE"), ("United Kingdom", "GB"), ("United States of America", "US"),
        ("Uruguay", "UY"), ("Uzbekistan", "UZ"), ("Vanuatu", "VU"), ("Venezuela", "VE"), ("Vietnam", "VN"),
        ("Yemen", "YE"), ("Zambia", "ZM"), ("Zimbabwe", "ZW"),
    ];

    public static Country[] Countries =>
        CountryList.Select((c, i) => new Country { Id = i + 1, Name = c.Name, IsoCode = c.Iso }).ToArray();
}
