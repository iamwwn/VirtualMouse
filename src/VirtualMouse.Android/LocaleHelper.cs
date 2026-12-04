using Android.Content;
using Android.Content.Res;
using Java.Util;

namespace VirtualMouse.Android;

internal static class LocaleHelper
{
    public static Context Wrap(Context baseContext, string language)
    {
        Locale? targetLocale = language switch
        {
            AppPreferences.LanguageEnglish => Locale.English,
            AppPreferences.LanguageChinese => Locale.SimplifiedChinese,
            _ => null
        };

        if (targetLocale is null)
            return baseContext;

        Locale.Default = targetLocale;
        var config = new Configuration(baseContext.Resources?.Configuration);
        config.SetLocale(targetLocale);
        return baseContext.CreateConfigurationContext(config) ?? baseContext;
    }
}
