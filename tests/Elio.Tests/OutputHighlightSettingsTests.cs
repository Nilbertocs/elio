using System.Text.Json;
using Avalonia.Controls;
using Elio.Core;
using Elio.UI;

namespace Elio.Tests;

[Collection(WindowCollection.Name)]
public sealed class OutputHighlightSettingsTests(WindowFixture app)
{
    [Fact]
    public void OldSettingsKeepTheBackground()
    {
        var old = JsonSerializer.Deserialize<AppSettings>("""{ "SchemaVersion": 1, "Highlights": [] }""");
        Assert.False(old!.HighlightText);
    }

    [Fact]
    public void TextColorUsesTheSameRulesAndOnlyChangesOnSave() => app.Run(window =>
    {
        AppSettings settings = AppServices.Settings;
        var rules = settings.Highlights;
        bool text = settings.HighlightText;
        try
        {
            settings.HighlightText = false;
            settings.Highlights = [new HighlightRule { Pattern = "error", Color = 0xff5555 }];
            AppServices.SaveSettings();
            _ = window.View.ShowSettingsAsync();
            window.Settle();
            var style = window.Find<ComboBox>("highlight-style", window.Dialogs);
            Assert.Equal(0, style.SelectedIndex);
            style.SelectedIndex = 1;
            Assert.Equal("#ff5555 error", window.Find<TextBox>("highlights", window.Dialogs).Text);
            Assert.False(AppServices.Appearance.HighlightText);
            window.Click(window.Find<Button>("primary", window.Dialogs));
            window.Settle();
            Assert.True(WindowDriver.Saved<AppSettings>("SettingsStore").HighlightText);
            Assert.True(AppServices.Appearance.HighlightText);
            var rule = Assert.Single(AppServices.Appearance.Highlights);
            Assert.Equal(0xff5555u, rule.Color);
            Assert.Matches(rule.Pattern, "ERROR");
        }
        finally
        {
            settings.HighlightText = text;
            settings.Highlights = rules;
            AppServices.SaveSettings();
        }
    });
}
