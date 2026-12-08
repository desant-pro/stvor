using System.Globalization;

namespace GidrNext;

public enum HydroQuantity { General, Level, Discharge, Area, Velocity, Width, Depth, Slope }

// Presentation only. Calculations, file serialization and editing retain the source double.
// RD 52.19.857-2016: 5.6.2.2, 5.6.4.6-10. Small-river area precision: 0.001 m2.
public static class HydroNumbers
{
    public static HydroQuantity Property(string? name) => name switch
    {
        "Level" or "Elevation" or "WaterLevel" or "Datum" => HydroQuantity.Level,
        "Discharge" or "Q" => HydroQuantity.Discharge,
        "Area" => HydroQuantity.Area,
        "MeanVelocity" or "Velocity" or "AverageVelocity" or "EffectiveVelocity" => HydroQuantity.Velocity,
        "Width" or "WetWidth" => HydroQuantity.Width,
        "Depth" or "MeanDepth" or "MaxDepth" => HydroQuantity.Depth,
        "Slope" or "EffectiveSlope" or "DefaultSlope" => HydroQuantity.Slope,
        _ => HydroQuantity.General
    };

    public static string Level(double? value, IFormatProvider? culture = null) => Format(value, HydroQuantity.Level, culture);
    public static string Flow(double? value, IFormatProvider? culture = null) => Format(value, HydroQuantity.Discharge, culture);
    public static string Format(double? value, HydroQuantity quantity = HydroQuantity.General, IFormatProvider? culture = null)
    {
        if (value is not double number || !double.IsFinite(number)) return "—";
        culture ??= CultureInfo.CurrentCulture;
        double magnitude = Math.Abs(number);
        if (quantity == HydroQuantity.Level) return Fixed(number, 2, culture);
        if (quantity == HydroQuantity.Depth) return Fixed(number, magnitude < 5 ? 2 : 1, culture);
        if (magnitude == 0) return "0";
        int significant = quantity == HydroQuantity.Slope || quantity == HydroQuantity.Discharge && magnitude < 1 ? 2 : 3;
        int decimals = significant - 1 - (int)Math.Floor(Math.Log10(magnitude));
        int maximumDecimals = quantity switch
        {
            HydroQuantity.Discharge or HydroQuantity.Area => 3,
            HydroQuantity.Velocity => 2,
            HydroQuantity.Width => 1,
            HydroQuantity.Slope => 6, // 0.001 per mille in the application's m/m units.
            _ => 99
        };
        decimals = Math.Min(decimals, maximumDecimals);
        if(decimals>15)return number.ToString("G"+significant,culture);
        // Decimal arithmetic avoids a binary tie such as 1.005 falling below the midpoint.
        if (magnitude >= 1e-27 && decimal.TryParse(number.ToString("R",CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out decimal exact))
        {
            decimal factor = (decimal)Math.Pow(10, Math.Clamp(-decimals, 0, 28));
            decimal rounded = decimals < 0 ? Math.Round(exact / factor, 0, MidpointRounding.AwayFromZero) * factor
                : Math.Round(exact, Math.Clamp(decimals, 0, 28), MidpointRounding.AwayFromZero);
            // A carry may change the significant-figure exponent (9.999 -> 10.0).
            if (rounded != 0) decimals = Math.Min(maximumDecimals, significant - 1 - (int)Math.Floor(Math.Log10((double)Math.Abs(rounded))));
            return rounded.ToString("F" + Math.Max(0, decimals), culture);
        }
        if (decimals >= 0 && maximumDecimals < 99) return Math.Round(number,decimals,MidpointRounding.AwayFromZero).ToString("F"+decimals,culture);
        return number.ToString("G" + significant, culture);
    }

    static string Fixed(double number, int decimals, IFormatProvider culture)
    {
        if (decimal.TryParse(number.ToString("R",CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out decimal exact))
            return Math.Round(exact, decimals, MidpointRounding.AwayFromZero).ToString("F" + decimals, culture);
        return number.ToString("F" + decimals, culture);
    }
}
