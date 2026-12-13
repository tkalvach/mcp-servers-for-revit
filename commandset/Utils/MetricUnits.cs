using System.Globalization;

namespace RevitMCPCommandSet.Utils
{
    /// <summary>
    /// Converts Revit internal units (feet) to the metric units returned by the tools.
    /// Fixed factors, so the code works the same on every Revit version and project setting.
    /// </summary>
    public static class MetricUnits
    {
        public static double Mm(double feet) => Math.Round(feet * 304.8, 1);

        public static double SquareMeters(double squareFeet) => Math.Round(squareFeet * 0.09290304, 3);

        public static double CubicMeters(double cubicFeet) => Math.Round(cubicFeet * 0.028316846592, 3);

        public static string MmText(double feet) => Mm(feet).ToString("0.#", CultureInfo.InvariantCulture);
    }
}
