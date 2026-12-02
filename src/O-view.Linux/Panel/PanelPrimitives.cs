using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using OView.App.Rendering;

namespace OView.Linux.Panel;

/// <summary>
/// The marks every piece of the panel draws with: a line of text, a soft rule, and the inset of
/// a card.
///
/// <para>Shared rather than repeated, so the sections cannot drift apart on the things that
/// would be visible immediately if they did.</para>
/// </summary>
internal static class PanelPrimitives
{
    /// <summary>Inset inside a tile or a banner card at the natural density.</summary>
    internal const double NaturalTilePadding = 10;

    /// <summary>How much of a hideable card's right side its sentences keep clear of the hide control.</summary>
    private const double HideControlReserveDip = 28;

    /// <summary>
    /// The hairline between blocks and above the off-plan row. Soft, because on a flat surface a
    /// full-strength line reads as a box.
    /// </summary>
    internal static Border SoftLine(LinuxPanelTheme theme) => new()
    {
        Height = 1,
        Background = theme["PanelBorder"],
        Opacity = PanelMetrics.SoftLineOpacity,
    };

    /// <summary>The line at the left of a table's data column, softer again than a row line.</summary>
    internal static Border ColumnLine(LinuxPanelTheme theme) => new()
    {
        Width = 1,
        Background = theme["PanelBorder"],
        Opacity = PanelMetrics.ColumnLineOpacity,
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    /// <summary>
    /// A palette colour at part strength, on the brush: an opacity on the element would fade
    /// whatever the element holds along with its line.
    /// </summary>
    internal static IBrush Softened(LinuxPanelTheme theme, string key, double strength) =>
        new SolidColorBrush(((ISolidColorBrush)theme[key]).Color, strength);

    /// <summary>
    /// A caption in capitals and letter-spaced. Spacing adds room after every letter including the
    /// last, so the first letter is indented by the same amount for the caption to sit centred in
    /// whatever holds it. A screen reader is given the words as written, which capitals would
    /// otherwise have it spell out.
    /// </summary>
    internal static TextBlock Caption(string words, double size, IBrush brush, FontWeight weight = FontWeight.Normal)
    {
        var caption = Text(words.ToUpperInvariant(), size, brush, weight);
        caption.LetterSpacing = size * PanelMetrics.LetterSpacingEm;
        caption.Margin = new Thickness(size * PanelMetrics.LetterSpacedIndentEm, 0, 0, 0);
        AutomationProperties.SetName(caption, words);
        return caption;
    }

    /// <summary>
    /// The amber card the no-data banner and the off-plan banner share: a semi-bold title and
    /// one or more detail lines, in the warn colours, on a rounded warn background.
    /// </summary>
    internal static Border WarnCard(LinuxPanelTheme theme, double padding, string title, params string[] lines)
    {
        var card = WarnSurface(theme, WarnLines(theme, title, lines));
        card.Padding = new Thickness(padding);
        return card;
    }

    /// <summary>
    /// The same card with <paramref name="hide"/> in its corner. Its sentences stop short of the
    /// control, so a long one wraps rather than running under it.
    /// </summary>
    internal static Border HideableWarnCard(
        LinuxPanelTheme theme, double padding, Control hide, string title, params string[] lines)
    {
        var words = WarnLines(theme, title, lines);
        words.Margin = new Thickness(padding, padding, HideControlReserveDip, padding);

        var layers = new Grid();
        layers.Children.Add(words);
        layers.Children.Add(hide);
        return WarnSurface(theme, layers);
    }

    private static StackPanel WarnLines(LinuxPanelTheme theme, string title, string[] lines)
    {
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(Text(title, 13, theme["WarnText"], FontWeight.SemiBold));
        foreach (var line in lines)
        {
            stack.Children.Add(Text(line, 11, theme["WarnText"]));
        }

        return stack;
    }

    private static Border WarnSurface(LinuxPanelTheme theme, Control content) => new()
    {
        Background = theme["WarnBg"],
        CornerRadius = new CornerRadius(6),
        Child = content,
    };

    internal static TextBlock Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = brush,
            FontWeight = weight,
            TextWrapping = TextWrapping.Wrap,
        };

        if (weight == FontWeight.SemiBold && SemiBoldFonts.Family is { } family)
        {
            block.FontFamily = family;
        }

        return block;
    }

    /// <summary>
    /// The panel's semibold: the default family's own semibold face where it has one, and its
    /// regular face emboldened where it does not.
    ///
    /// <para>Asked for semibold, fontconfig answers a family with no semibold face, DejaVu Sans
    /// (Ubuntu's default) among them, with its Bold face, which is a tenth wider than its regular:
    /// "4200.0M" then needs 59 pixels of a column's 56. An emboldened regular face keeps the
    /// regular's widths, which is what the columns were measured against. A family with a real
    /// semibold, Segoe UI on Windows, is drawn exactly as before.</para>
    ///
    /// <para>A collection of its own, because a text block names a family and a weight, not a
    /// face; the font manager asks the collection for the face. Registered the first time it is
    /// asked for once the toolkit has a font manager, and not before, so building a panel with no
    /// fonts at all still works.</para>
    /// </summary>
    private sealed class SemiBoldFonts : FontCollectionBase
    {
        private static readonly Uri CollectionKey = new("fonts:OViewPanel");

        private static readonly Lock Registering = new();

        private static FontFamily? _family;

        private readonly ConcurrentDictionary<(FontStyle, FontStretch), GlyphTypeface> _emboldened = new();

        public override Uri Key => CollectionKey;

        /// <summary>The family to name, or null while the toolkit has no font manager to register with.</summary>
        internal static FontFamily? Family
        {
            get
            {
                lock (Registering)
                {
                    if (_family is null && HasFontManager())
                    {
                        FontManager.Current.AddFontCollection(new SemiBoldFonts());
                        _family = new FontFamily($"{CollectionKey}#SemiBold");
                    }

                    return _family;
                }
            }
        }

        public override bool TryGetGlyphTypeface(
            string familyName, FontStyle style, FontWeight weight, FontStretch stretch,
            [NotNullWhen(true)] out GlyphTypeface? glyphTypeface)
        {
            var system = FontManager.Current.SystemFonts;
            var family = FontManager.Current.DefaultFontFamily.Name;

            if (!system.TryGetGlyphTypeface(family, style, weight, stretch, out glyphTypeface))
            {
                return false;
            }

            if (glyphTypeface.Weight <= FontWeight.SemiBold
                || !system.TryGetGlyphTypeface(family, style, FontWeight.Normal, stretch, out var regular)
                || regular.Weight >= FontWeight.SemiBold)
            {
                return true;
            }

            glyphTypeface = _emboldened.GetOrAdd(
                (style, stretch), _ => new GlyphTypeface(regular.PlatformTypeface, FontSimulations.Bold));
            return true;
        }

        /// <summary>A character the face lacks is found the way any other text finds it.</summary>
        public override bool TryMatchCharacter(
            int codepoint, FontStyle style, FontWeight weight, FontStretch stretch, string? familyName,
            CultureInfo? culture, out Typeface typeface) =>
            FontManager.Current.SystemFonts.TryMatchCharacter(
                codepoint, style, weight, stretch, FontManager.Current.DefaultFontFamily.Name, culture, out typeface);

        private static bool HasFontManager()
        {
            try
            {
                return FontManager.Current is not null;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }
}
