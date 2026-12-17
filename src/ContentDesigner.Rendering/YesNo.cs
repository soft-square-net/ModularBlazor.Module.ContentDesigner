namespace soft.square.net.ContentDesigner.Rendering;

/// <summary>How a page answers a yes-or-no value (DynamicFields' Boolean): نعم or لا in Arabic, Yes or No in any other language.</summary>
internal static class YesNo
{
    public static string Of(bool value, string culture) => (value, Arabic(culture)) switch
    {
        (true, true) => "نعم",
        (false, true) => "لا",
        (true, false) => "Yes",
        (false, false) => "No"
    };

    private static bool Arabic(string culture) => culture.Split('-')[0].Equals("ar", StringComparison.OrdinalIgnoreCase);
}
