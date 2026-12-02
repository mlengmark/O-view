using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using OView.App.Rendering;
using OView.Core.Models;
using OView.Linux.Panel;
using OView.Presentation.Samples;

namespace OView.Linux.Tests;

// Temporary: reports what Ubuntu resolves the table figures to. Removed before review.
public class ZzFontDiagnosticTests
{
    [Fact]
    public void ReportFonts()
    {
        typeof(PanelShortScreenTests).GetMethod("UseRealFonts", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        var sb = new StringBuilder();
        sb.AppendLine($"Default family: {FontManager.Current.DefaultFontFamily.Name}");
        sb.AppendLine($"Avalonia: {typeof(TextBlock).Assembly.GetName().Version}");
        try
        {
            sb.AppendLine("Installed: " + string.Join(", ", FontManager.Current.SystemFonts.Select(f => f.Name).Take(60)));
        }
        catch (Exception e) { sb.AppendLine("SystemFonts threw " + e.GetType().Name); }

        foreach (var name in new[] { "longest-figures", "longest-figures-models" })
        {
            var state = SampleStates.All.Single(s => s.Name == name);
            var panel = PanelSampleRenderer.Build(state, false, PanelDensity.Normal);
            PanelSampleRenderer.LayOut(panel);
            sb.AppendLine($"== {name}");
            foreach (var t in panel.GetVisualDescendants().OfType<TextBlock>())
            {
                if (t.GetVisualParent() is not Grid g || !g.ColumnDefinitions.Any(c => c.Width.IsAbsolute))
                {
                    continue;
                }
                var col = Grid.GetColumn(t);
                var colW = col < g.ColumnDefinitions.Count ? g.ColumnDefinitions[col].ActualWidth : -1;
                sb.AppendLine($"  '{t.Text}' w={t.FontWeight} sz={t.FontSize} lines={t.TextLayout.TextLines.Count} layoutW={t.TextLayout.WidthIncludingTrailingWhitespace:0.00} bounds={t.Bounds.Width:0.00} col={colW:0.00} margin={t.Margin} {Typeface(t.TextLayout)}");
            }
        }

        foreach (var weight in new[] { FontWeight.Normal, FontWeight.SemiBold, FontWeight.Bold })
        {
            foreach (var tnum in new[] { false, true })
            {
                var tb = new TextBlock { Text = "4200.0M", FontSize = 12, FontWeight = weight };
                if (tnum) tb.FontFeatures = [new FontFeature { Tag = "tnum" }];
                tb.Measure(Size.Infinity);
                sb.AppendLine($"free 4200.0M {weight} tnum={tnum}: {tb.DesiredSize.Width:0.00} {Typeface(tb.TextLayout)}");
            }
        }

        Assert.Fail(sb.ToString());
    }

    private static string Typeface(TextLayout layout)
    {
        var parts = new List<string>();
        foreach (var line in layout.TextLines)
        {
            foreach (var run in line.TextRuns)
            {
                if (run is ShapedTextRun s)
                {
                    var gt = s.GlyphRun.GlyphTypeface;
                    parts.Add($"[{gt.FamilyName} {gt.Weight} {gt.Style} sim={gt.FontSimulations}]");
                }
            }
        }
        return string.Join("", parts.Distinct());
    }
}
