namespace WikiViewer.Core.Services
{
    public static class AppThemeSupport
    {
        public static AppAppearance FromLegacyValue(int value) => value == 2 ? AppAppearance.Windows11SunValley :
            value == 3 ? AppAppearance.Windows10Fluent : value == 1 ? AppAppearance.Windows10 : AppAppearance.Automatic;

        public static bool IsSupported(AppAppearance theme, bool mica, bool acrylic)
        {
            switch (theme)
            {
                case AppAppearance.Automatic:
                case AppAppearance.Windows10:
                    return true;
                case AppAppearance.Windows10Fluent:
                    return acrylic;
                case AppAppearance.Windows11SunValley:
                    return mica && acrylic;
                default:
                    return false;
            }
        }

        public static AppAppearance Resolve(AppAppearance requested, bool mica, bool acrylic)
        {
            if ((requested == AppAppearance.Automatic || requested == AppAppearance.Windows11SunValley) && mica && acrylic)
                return AppAppearance.Windows11SunValley;
            if (requested != AppAppearance.Windows10 && acrylic)
                return AppAppearance.Windows10Fluent;
            return AppAppearance.Windows10;
        }
    }
}
