
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Sam_Plugin;
using SamSharp;
using YStreamUtils.SDK.Plugin;

[assembly: PluginManifest(
    "Sam_Plugin", 
    "v1.0.1", 
    "SAM Integration, because it's funny",
    "YStreamUtils",
    "YStreamUtils-Plugin-Registry",
    ["network"],
    ["ysnt-yes"],
    typeof(Sam_Plugin_Settings),
    ReadmeUrl = "https://raw.githubusercontent.com/YStreamUtils/YStreamUtils-Plugin-Registry/master/plugins/Sam_Plugin/README.md",
    ChangelogUrl = "https://raw.githubusercontent.com/YStreamUtils/YStreamUtils-Plugin-Registry/master/plugins/Sam_Plugin/CHANGELOG.md")]

namespace Sam_Plugin;

public class Sam_Plugin_Settings
{
    private const string ByteOrRangePattern = @"^\d{1,3}(-\d{1,3})?$";
    private const string ByteOrRangeError = "Enter a value from 0-255 or a min-max range (e.g., 64-75).";

    [Display(Name = "Pitch")]
    [Description("Voice pitch (0-255, or a min-max range like 64-75).")]
    [DefaultValue("64")]
    [RegularExpression(ByteOrRangePattern, ErrorMessage = ByteOrRangeError)]
    public string Pitch { get; set; } = "64";

    [Display(Name = "Mouth")]
    [Description("Mouth cavity resonance (0-255, or a min-max range).")]
    [DefaultValue("128")]
    [RegularExpression(ByteOrRangePattern, ErrorMessage = ByteOrRangeError)]
    public string Mouth { get; set; } = "128";

    [Display(Name = "Throat")]
    [Description("Throat resonance (0-255, or a min-max range).")]
    [DefaultValue("128")]
    [RegularExpression(ByteOrRangePattern, ErrorMessage = ByteOrRangeError)]
    public string Throat { get; set; } = "128";

    [Display(Name = "Speed")]
    [Description("Speech speed (0-255, or a min-max range; lower is faster).")]
    [DefaultValue("72")]
    [RegularExpression(ByteOrRangePattern, ErrorMessage = ByteOrRangeError)]
    public string Speed { get; set; } = "72";

    [Display(Name = "Sing Mode")]
    [Description("Enables robotic monotone singing pitch.")]
    [DefaultValue(false)]
    public bool SingMode { get; set; } = false;
}
public partial class Sam_Plugin : PluginBase<Sam_Plugin_Settings>
{
    public static class OptionSamples
    {
        private static byte NextByte(int min, int max) => (byte)Random.Shared.Next(min, max + 1);

        public static Options JohnWard => new(pitch: NextByte(64, 75));
        public static Options FatherGarcia => new(pitch: 100, mouth: 100, speed: 85);
        public static Options FatherAllred => new(pitch: 50, mouth: 90, speed: 70);
        public static Options LisaPearson => new(pitch: 40, mouth: 50);
        public static Options GaryMiller => new(pitch: 110, mouth: 150, throat: 100, speed: NextByte(80, 110));
        public static Options AmyMartinPossessed => new(pitch: 150, mouth: 150, throat: 200, speed: 100);
        public static Options AmyMartinHuman => new(pitch: 30, mouth: 50, throat: 10, speed: 100);
        public static Options MichaelDaviesPossessed => new(pitch: 30, mouth: 185, speed: 100);
        public static Options MichaelDaviesHuman => new(pitch: 40, mouth: 188, throat: 245);
        public static Options TiffanyRobinson => new(pitch: 30, mouth: 75, throat: 20, speed: 85);
        public static Options PoliceOfficer => new(pitch: 90, throat: 100, speed: NextByte(60, 70));
        public static Options Thrall => new(pitch: 144, mouth: 170, speed: NextByte(40, 100));
    }
    
    private Options _defaultOptions = new();
    
    protected override Task OnSettingsUpdatedAsync(Sam_Plugin_Settings settings)
    {
        _defaultOptions = new Options(
            pitch: ParseByte(settings.Pitch, 64),
            mouth: ParseByte(settings.Mouth, 128),
            throat: ParseByte(settings.Throat, 128),
            speed: ParseByte(settings.Speed, 72),
            singMode: settings.SingMode
        );

        return Task.CompletedTask;
    }

    public byte[] SpeakToBytes(string text, Options? options = null)
    {
        var sanitized = SanitizeText(text);
        if (string.IsNullOrEmpty(sanitized)) return [];

        var sam = new Sam(options ?? _defaultOptions);
        return sam.Speak(sanitized);
    }

    public Task<byte[]> SpeakToBytesAsync(string text, Options? options = null)
    {
        var sanitized = SanitizeText(text);
        if (string.IsNullOrEmpty(sanitized)) return Task.FromResult(Array.Empty<byte>());

        var sam = new Sam(options ?? _defaultOptions);
        return sam.SpeakAsync(sanitized);
    }

    /// <summary>
    /// Strips characters unsupported by SAM, keeping ASCII letters, digits, spaces, and basic punctuation.
    /// </summary>
    private static string SanitizeText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var filtered = UnsupportedCharsRegex().Replace(text, " ");
        return CollapseSpacesRegex().Replace(filtered, " ").Trim();
    }

    [GeneratedRegex(@"[^a-zA-Z0-9\s.,?!']")]
    private static partial Regex UnsupportedCharsRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex CollapseSpacesRegex();
    
    private static byte ParseByte(string value, byte fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;

        var parts = value.Split('-');
        if (parts.Length == 2 && byte.TryParse(parts[0], out var min) && byte.TryParse(parts[1], out var max))
            return (byte)Random.Shared.Next(min, max + 1);

        return byte.TryParse(value, out var exact) ? exact : fallback;
    }

}