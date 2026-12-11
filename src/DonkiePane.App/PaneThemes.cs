using System.Windows;
using System.Windows.Media;
using DonkiePane.Core;

namespace DonkiePane.App;

public enum PatternKind
{
    None,

    /// <summary>Ruit: brede en smalle banen die elkaar kruisen, zoals een Schotse ruit.</summary>
    Plaid,

    /// <summary>Gingang: gelijke horizontale en verticale banen (de klassieke theedoek).</summary>
    Gingham,

    /// <summary>Verticale strepen.</summary>
    Stripes,
}

/// <summary>Kleuren van een thema. Alle kleuren zijn "#RRGGBB". Het patroon verschijnt alleen als het pane "Ruitpatroon" aan heeft.</summary>
public sealed record PaneTheme(
    string Id,
    string Name,
    string Base,        // donkere achtergrond
    string Title,       // titelbalk en vinkjes
    string Accent,      // ster (belangrijk)
    PatternKind Pattern,
    string PatternColor);

/// <summary>De kleuren die een pane werkelijk krijgt, na thema, eigen kleur en patroonkeuze.</summary>
public sealed record PaneLook(
    string Base,
    string Title,
    string TitleText,
    string Check,
    string Accent,
    PatternKind Pattern,   // None = effen
    string PatternColor,
    double Opacity);

public static class PaneThemes
{
    /// <summary>Rustig en zakelijk is de standaard; de gekleurde thema's blijven beschikbaar.</summary>
    public const string DefaultId = "antraciet";

    public static readonly IReadOnlyList<PaneTheme> All =
    [
        new("antraciet", "Antraciet", "#1B1C1E", "#4A4F57", "#F2C14E", PatternKind.Gingham, "#FFFFFF"),
        new("blauw", "Blauw", "#161B24", "#2F5D9E", "#F2C14E", PatternKind.Plaid, "#5B8FD6"),
        new("groen", "Groen", "#151D18", "#3E7B57", "#F2C14E", PatternKind.Gingham, "#5FB080"),
        new("klassiek-rood", "Rood", "#201A1A", "#B3262D", "#F2C14E", PatternKind.Plaid, "#D8454D"),
        new("mosterd", "Mosterd", "#211C12", "#A8741A", "#FFE08A", PatternKind.Stripes, "#D9A441"),

        // Dezelfde thema's als in Dockey, met dezelfde ID's (effen, zonder de kleurverlopen van de balk; een witte ster valt weg in lichte panes).
        new("rookglas", "Rookglas", "#1C1E27", "#3A3F50", "#7CC4FF", PatternKind.Gingham, "#7CC4FF"),
        new("glas", "Glas", "#4C5A74", "#6B7C9C", "#F2C14E", PatternKind.Plaid, "#A9B8D6"),
        new("zwart", "Zwart", "#0B0B0D", "#2A2A30", "#F2C14E", PatternKind.Stripes, "#FFFFFF"),
        new("wit", "Wit", "#2B2D33", "#F4F4F7", "#4A8FE7", PatternKind.Gingham, "#FFFFFF"),
        new("middernacht", "Nacht", "#171637", "#3D3787", "#A3ADFF", PatternKind.Plaid, "#8C93F0"),
        new("gloed", "Gloed", "#3A1838", "#B8502C", "#FFC27A", PatternKind.Stripes, "#E8814A"),
        new("oceaan", "Oceaan", "#0B3550", "#0E6A80", "#6EE0F5", PatternKind.Gingham, "#6EE0F5"),
        new("bos", "Bos", "#143226", "#2E6B4E", "#8BE3A8", PatternKind.Plaid, "#6FC48E"),
        new("bloesem", "Bloesem", "#3A1830", "#F2C4DA", "#F06292", PatternKind.Gingham, "#F7A8CC"),
        new("zand", "Zand", "#33261A", "#E6CFA6", "#E08A4A", PatternKind.Stripes, "#DCBE90"),
        new("contrast", "Contrast", "#000000", "#FFEE00", "#FFEE00", PatternKind.Gingham, "#FFFFFF"),
    ];

    /// <summary>De stappen in het menu en in Instellingen: hoeveel procent doorzichtig (0 = massief).</summary>
    public static readonly IReadOnlyList<int> TransparencySteps = [0, 10, 20, 30, 40, 50, 60, 70, 80];

    /// <summary>Hoeveel procent doorzichtig een ondoorzichtigheid is (0,7 → 30).</summary>
    public static int TransparencyPercent(double opacity) => (int)Math.Round((1 - opacity) * 100);

    /// <summary>De ondoorzichtigheid bij zoveel procent doorzichtig (30 → 0,7).</summary>
    public static double OpacityFor(int transparencyPercent) => 1 - transparencyPercent / 100.0;

    /// <summary>Het thema met dit ID; onbekend of leeg = <paramref name="fallback"/>, en anders het standaardthema.</summary>
    public static PaneTheme Get(string? id, string? fallback = null) =>
        All.FirstOrDefault(t => t.Id == id) ?? All.FirstOrDefault(t => t.Id == fallback) ?? All.First(t => t.Id == DefaultId);

    /// <summary>
    /// Het thema dat dit pane krijgt: zijn eigen, of anders dat uit Instellingen → Uiterlijk (<paramref name="standardTheme"/>).
    /// </summary>
    public static PaneTheme For(Pane pane, string? standardTheme) => Get(pane.Theme, standardTheme);

    /// <summary>Zoek uit welke kleuren dit pane krijgt, met het standaardthema en -transparantie. <paramref name="lightMode"/>: lichte panes (achtergrond licht, tekst donker).</summary>
    public static PaneLook Resolve(Pane pane, bool lightMode = false) => Resolve(pane, PaneStyle.Default with { Light = lightMode });

    /// <summary>
    /// Zoek uit welke kleuren dit pane krijgt. Zonder eigen thema of transparantie gelden die uit
    /// <paramref name="style"/> (Instellingen → Uiterlijk).
    /// </summary>
    public static PaneLook Resolve(Pane pane, PaneStyle style)
    {
        var look = ResolveDark(pane, style);
        if (!style.Light) return look;

        // Licht: een heel lichte tint van de titelkleur als achtergrond; titelbalk en patroon blijven in de themakleur.
        var title = (Color)ColorConverter.ConvertFromString(look.Title);
        return look with
        {
            Base = Hex(Mix(title, Colors.White, 0.88)),
            Check = Hex(Luminance(title) > 0.75 ? Mix(title, Colors.Black, 0.45) : title), // een bijna wit vinkje valt weg
            PatternColor = Hex(Mix(title, Colors.White, 0.2)),
        };
    }

    private static PaneLook ResolveDark(Pane pane, PaneStyle style)
    {
        var theme = For(pane, style.Theme);
        var pattern = pane.ShowPattern ? theme.Pattern : PatternKind.None;
        var opacity = pane.EffectiveOpacity(style.Opacity);

        if (!TryParseColor(pane.CustomColor, out var custom))
        {
            TryParseColor(theme.Title, out var title);
            return new PaneLook(theme.Base, theme.Title, TitleTextOn(title), theme.Title, theme.Accent, pattern, theme.PatternColor, opacity);
        }

        // Eigen kleur: de titelbalk krijgt die kleur, de achtergrond een donkere variant ervan.
        return new PaneLook(
            Base: Hex(Mix(custom, Colors.Black, 0.82)),
            Title: Hex(custom),
            TitleText: TitleTextOn(custom),
            Check: Hex(Luminance(custom) < 0.2 ? Mix(custom, Colors.White, 0.5) : custom), // een bijna zwart vinkje valt weg
            Accent: theme.Accent,
            Pattern: pane.ShowPattern ? PatternKind.Gingham : PatternKind.None,
            PatternColor: Hex(Mix(custom, Colors.White, 0.35)),
            Opacity: opacity);
    }

    /// <summary>Zet de kleuren van <paramref name="pane"/> als resources, zodat alle onderdelen ze (dynamisch) overnemen.</summary>
    public static void Apply(ResourceDictionary resources, Pane pane, bool lightMode = false) =>
        Apply(resources, pane, PaneStyle.Default with { Light = lightMode });

    /// <inheritdoc cref="Apply(ResourceDictionary, Pane, bool)"/>
    public static void Apply(ResourceDictionary resources, Pane pane, PaneStyle style)
    {
        var lightMode = style.Light;
        var look = Resolve(pane, style);
        resources["PaneBackground"] = CreateBackground(look);
        resources["PaneTitleBackground"] = Solid(look.Title, Math.Min(1.0, look.Opacity + 0.08));
        resources["PaneTitleText"] = Solid(look.TitleText, 1);
        resources["PaneCheck"] = Solid(look.Check, 1);
        resources["PaneAccent"] = Solid(look.Accent, 1);
        resources["PaneBorder"] = EdgeLight(lightMode);

        // Tekst en markeringen: licht op donker, of donker op licht.
        var ink = lightMode ? "#1B1C1E" : "#F5F3EF";
        var line = lightMode ? "#000000" : "#FFFFFF";
        resources["PaneText"] = Solid(ink, 1);
        resources["PaneMutedText"] = Solid(ink, 0.65);
        resources["PaneDivider"] = Solid(line, 0.09);
        resources["PaneHover"] = Solid(line, lightMode ? 0.06 : 0.08);
        resources["PaneHoverBorder"] = Solid(line, 0.1);
        resources["PaneInputBackground"] = Solid(line, lightMode ? 0.05 : 0.1);
        resources["PaneInputBorder"] = Solid(line, lightMode ? 0.16 : 0.12);
        resources["PaneSelectionInactiveBorder"] = Solid(line, 0.22);
        resources["PaneOverdue"] = Solid(lightMode ? "#C42B1C" : "#FF9A8A", 1);
        resources["PaneCheckRing"] = Solid(ink, 0.55);
        resources["PaneScrollThumb"] = Solid(ink, 0.35);
        resources["PaneScrollThumbHover"] = Solid(ink, 0.65);
        resources["PaneScrollThumbDrag"] = Solid(ink, 0.8);
        resources["PaneButtonHover"] = Solid(line, lightMode ? 0.09 : 0.12);
        resources["PaneButtonPressed"] = Solid(line, lightMode ? 0.05 : 0.07);
        resources["PaneInputHoverBorder"] = Solid(line, 0.2);
        resources["PaneInputFocusBackground"] = lightMode ? Solid("#FFFFFF", 0.95) : Solid("#1C1D20", 0.9);
        if (lightMode) resources.Remove("PaneTextShadow"); // donkere tekst op een licht vlak heeft geen schaduw nodig
        else resources["PaneTextShadow"] = TextShadow();

        // Selectie en markeringen in de accentkleur van Windows, net als op het bureaublad.
        var accent = SystemAccent(lighter: !lightMode);
        resources["PaneSelection"] = Solid(accent, 0.30);
        resources["PaneSelectionBorder"] = Solid(accent, 0.75);
        resources["PaneAccentLine"] = Solid(accent, 1);
    }

    /// <summary>Een rand die van boven iets lichter is, alsof er licht op de rand van glas valt.</summary>
    private static Brush EdgeLight(bool lightMode)
    {
        var brush = lightMode
            ? new LinearGradientBrush(Color.FromArgb(0x14, 0, 0, 0), Color.FromArgb(0x2E, 0, 0, 0), 90)
            : new LinearGradientBrush(Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF), 90);
        brush.Freeze();
        return brush;
    }

    private static System.Windows.Media.Effects.Effect TextShadow()
    {
        var shadow = new System.Windows.Media.Effects.DropShadowEffect
        {
            BlurRadius = 4, ShadowDepth = 1, Direction = 270, Opacity = 0.75, Color = Colors.Black,
        };
        shadow.Freeze();
        return shadow;
    }

    /// <summary>Licht of donker, na de keuze "zoals Windows" (de instelling voor apps in Windows).</summary>
    public static bool IsLight(AppTheme appearance)
    {
        if (appearance != AppTheme.System) return appearance == AppTheme.Light;
        try
        {
            return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 0) is int value && value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or System.IO.IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// De accentkleur die je in Windows hebt gekozen (Instellingen → Persoonlijke instellingen → Kleuren), of het
    /// standaardblauw van Windows. <paramref name="lighter"/>: een lichtere variant, goed leesbaar op een donker pane.
    /// </summary>
    public static Color SystemAccent(bool lighter)
    {
        var accent = Color.FromRgb(0x00, 0x78, 0xD4);
        try
        {
            // AccentColor is 0xAABBGGRR.
            if (Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null) is int abgr)
                accent = Color.FromRgb((byte)abgr, (byte)(abgr >> 8), (byte)(abgr >> 16));
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or System.IO.IOException or UnauthorizedAccessException) { }
        return lighter ? Mix(accent, Colors.White, 0.35) : accent;
    }

    // ---------- Kleurhulp ----------

    /// <summary>Leest "#RRGGBB"; alles anders (leeg, kapot) geldt als geen eigen kleur.</summary>
    public static bool TryParseColor(string? hex, out Color color)
    {
        color = default;
        if (hex is not { Length: 7 } || hex[0] != '#') return false;
        if (!int.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return false;
        color = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }

    public static string ToHex(Color color) => Hex(color);

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Donkere titeltekst op een lichte titelbalk (Wit, Zand, een lichte eigen kleur), anders lichte.</summary>
    private static string TitleTextOn(Color title) => Luminance(title) > 0.62 ? "#1B1C1E" : "#F5F0E8";

    /// <summary>Hoe licht een kleur oogt, van 0 (zwart) tot 1 (wit).</summary>
    private static double Luminance(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;

    /// <summary>Mengt <paramref name="from"/> met <paramref name="to"/>; <paramref name="amount"/> 0 = from, 1 = to.</summary>
    private static Color Mix(Color from, Color to, double amount) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * amount),
        (byte)Math.Round(from.G + (to.G - from.G) * amount),
        (byte)Math.Round(from.B + (to.B - from.B) * amount));

    private static SolidColorBrush Solid(string hex, double opacity) => Solid((Color)ColorConverter.ConvertFromString(hex), opacity);

    private static SolidColorBrush Solid(Color color, double opacity)
    {
        color.A = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    // ---------- Achtergrond ----------

    private static Brush CreateBackground(PaneLook look)
    {
        var basis = Solid(look.Base, look.Opacity);
        if (look.Pattern == PatternKind.None) return basis;

        // Doorzichtige banen in de patroonkleur; waar ze kruisen wordt het
        // vanzelf donkerder, net als bij geweven stof. Zacht, zodat het niet druk wordt.
        var band = Solid(look.PatternColor, 0x1C / 255.0);
        var thin = Solid(look.PatternColor, 0x14 / 255.0);

        var tile = new DrawingGroup();
        double size;
        switch (look.Pattern)
        {
            case PatternKind.Plaid:
                size = 64;
                tile.Children.Add(Rect(basis, 0, 0, size, size));
                AddBands(tile, band, 8, 20);   // brede baan
                AddBands(tile, thin, 44, 6);   // smalle baan
                break;
            case PatternKind.Gingham:
                size = 32;
                tile.Children.Add(Rect(basis, 0, 0, size, size));
                AddBands(tile, band, 0, 16);
                break;
            default: // Stripes
                size = 24;
                tile.Children.Add(Rect(basis, 0, 0, size, size));
                tile.Children.Add(Rect(band, 0, 0, 10, size));
                break;
        }

        var brush = new DrawingBrush(tile)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, size, size),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, size, size),
            ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>Een verticale en een horizontale baan op dezelfde afstand.</summary>
    private static void AddBands(DrawingGroup group, Brush brush, double start, double width)
    {
        group.Children.Add(Rect(brush, start, 0, width, 10_000)); // verticaal
        group.Children.Add(Rect(brush, 0, start, 10_000, width)); // horizontaal
    }

    private static GeometryDrawing Rect(Brush brush, double x, double y, double w, double h) =>
        new(brush, null, new RectangleGeometry(new Rect(x, y, w, h)));
}
