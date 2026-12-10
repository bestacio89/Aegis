using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using FluentAssertions;
using Xunit;

namespace Aegis.Wpf.Tests.Accessibility;

[Collection("WPF STA")]
public sealed class ThemeContrastTests
{
    private static readonly string[] SurfaceKeys =
    [
        "Brush.Ink",
        "Brush.Panel",
        "Brush.PanelElevated"
    ];

    [Fact]
    public void TextAndStatusTokens_MeetWcagAaForNormalText()
    {
        RunOnSta(() =>
        {
            var theme = LoadTheme();
            var foregroundKeys = new[]
            {
                "Brush.TextPrimary",
                "Brush.TextMuted",
                "Brush.TextDisabled",
                "Brush.StatusCritical",
                "Brush.StatusBlocker",
                "Brush.StatusWarning",
                "Brush.StatusCompliant"
            };

            foreach (var foregroundKey in foregroundKeys)
            {
                foreach (var surfaceKey in SurfaceKeys)
                {
                    var ratio = ContrastRatio(GetColor(theme, foregroundKey), GetColor(theme, surfaceKey));

                    ratio.Should().BeGreaterThanOrEqualTo(
                        4.5,
                        $"{foregroundKey} must remain readable on {surfaceKey}");
                }
            }
        });
    }

    [Fact]
    public void ControlBoundaryAndFocusTokens_MeetNonTextContrast()
    {
        RunOnSta(() =>
        {
            var theme = LoadTheme();
            var foregroundKeys = new[]
            {
                "Brush.ControlBorder",
                "Brush.FocusRing"
            };

            foreach (var foregroundKey in foregroundKeys)
            {
                foreach (var surfaceKey in SurfaceKeys)
                {
                    var ratio = ContrastRatio(GetColor(theme, foregroundKey), GetColor(theme, surfaceKey));

                    ratio.Should().BeGreaterThanOrEqualTo(
                        3.0,
                        $"{foregroundKey} must remain distinguishable on {surfaceKey}");
                }
            }
        });
    }

    [Fact]
    public void LineToken_RemainsDecorativeAndDistinctFromControlBoundary()
    {
        RunOnSta(() =>
        {
            var theme = LoadTheme();

            foreach (var surfaceKey in SurfaceKeys)
            {
                var ratio = ContrastRatio(GetColor(theme, "Brush.Line"), GetColor(theme, surfaceKey));
                ratio.Should().BeLessThan(
                    3.0,
                    "the line token remains suitable for decorative separators, not sole control boundaries");
            }

            theme.Contains("Brush.ControlBorder").Should().BeTrue();
            theme.Contains("Brush.FocusRing").Should().BeTrue();
        });
    }

    [Fact]
    public void LayoutAndTypographyTokens_MeetTheApprovedFoundation()
    {
        RunOnSta(() =>
        {
            var theme = LoadTheme();

            theme["Layout.FocusRingThickness"].Should().Be(2.0);
            theme["Layout.ControlMinHeight"].Should().Be(32.0);
            theme["Spacing.4"].Should().Be(new Thickness(4));
            theme["Spacing.8"].Should().Be(new Thickness(8));

            var captionStyle = theme["Text.Caption"].Should().BeOfType<Style>().Which;
            var captionFontSizeSetters = captionStyle.Setters
                .OfType<Setter>()
                .Where(setter => setter.Property == TextBlock.FontSizeProperty)
                .ToArray();

            captionFontSizeSetters.Should().ContainSingle();
            captionFontSizeSetters[0].Value.Should().BeOfType<double>()
                .Which.Should().BeGreaterThanOrEqualTo(12);

            foreach (var styleKey in new[] { "Text.Eyebrow", "Grid.LedgerHeader" })
            {
                var style = theme[styleKey].Should().BeOfType<Style>().Which;
                var fontSizeSetters = style.Setters
                    .OfType<Setter>()
                    .Where(setter => setter.Property == TextBlock.FontSizeProperty)
                    .ToArray();

                fontSizeSetters.Should().NotBeEmpty();

                foreach (var setter in fontSizeSetters)
                {
                    setter.Value.Should().BeOfType<double>()
                        .Which.Should().BeGreaterThanOrEqualTo(12);
                }
            }
        });
    }

    private static ResourceDictionary LoadTheme()
    {
        var themePath = Path.Combine(
            AppContext.BaseDirectory,
            "ApplicationXaml",
            "Themes",
            "Aegistheme.xaml");

        using var themeStream = File.OpenRead(themePath);

        return (ResourceDictionary)XamlReader.Load(themeStream);
    }

    private static Color GetColor(ResourceDictionary dictionary, string key) =>
        dictionary[key] is SolidColorBrush brush
            ? brush.Color
            : throw new InvalidOperationException($"Theme resource '{key}' is not a SolidColorBrush.");

    private static double ContrastRatio(Color first, Color second)
    {
        var firstLuminance = RelativeLuminance(first);
        var secondLuminance = RelativeLuminance(second);
        var lighter = Math.Max(firstLuminance, secondLuminance);
        var darker = Math.Min(firstLuminance, secondLuminance);

        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(Color color)
    {
        static double Linearize(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045
                ? value / 12.92
                : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(color.R)
            + 0.7152 * Linearize(color.G)
            + 0.0722 * Linearize(color.B);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}