using Avalonia.Controls;
using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;
using Elio.Core;
using Elio.UI.Terminal;

namespace Elio.UI;

public sealed partial class DialogHost
{
    private sealed class OutputHighlightFields
    {
        private readonly ComboBox _style = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Tag = "highlight-style" };
        private readonly TextBlock _problem = new() { Foreground = ElioColors.Danger, TextWrapping = TextWrapping.Wrap, Tag = "highlight-error" };
        private string[] _files = [];
        private bool _listing;
        private readonly StackPanel _rulesField;

        public StackPanel View { get; }

        public OutputHighlightFields(AppSettings settings, TextBox rules)
        {
            _rulesField = Field(L.T("Text to highlight (one per line: #ff5555 error)"), rules);
            View = Field(L.T("Output highlighting"), _style);
            View.Spacing = 5;
            View.Children.Add(_problem);
            View.Children.Add(_rulesField);
            Reload(settings.HighlightSchemeFile, settings.HighlightText);
            _style.DropDownOpened += (_, _) => Reload(FileName, _style.SelectedIndex == 1);
            _style.SelectionChanged += (_, _) =>
            {
                if (!_listing) TryRead(out _);
            };
        }

        private string? FileName => _style.SelectedIndex >= 2 ? _files[_style.SelectedIndex - 2] : null;

        private void Reload(string? file, bool text)
        {
            _listing = true;
            try
            {
                string? warning = null;
                try { _files = HighlightSchemes.Files(HighlightSchemes.Folder); }
                catch (Exception ex) when (HighlightSchemes.FileProblem(ex)) { _files = []; warning = ex.Message; }
                // Keep a missing choice visible so saving other settings cannot silently switch schemes.
                if (file is not null && !_files.Contains(file)) _files = [.. _files, file];

                var names = new List<string> { L.T("Background"), L.T("Text color") };
                foreach (string name in _files)
                {
                    string title;
                    try { title = HighlightSchemes.Read(HighlightSchemes.Folder, name, nameOnly: true).Name; }
                    catch (Exception ex) when (HighlightSchemes.FileProblem(ex)) { title = name; }
                    names.Add(names.Contains(title) ? $"{title} ({name})" : title);
                }
                _style.ItemsSource = names;
                _style.SelectedIndex = file is null ? (text ? 1 : 0) : Array.IndexOf(_files, file) + 2;
                if (TryRead(out _) && warning is not null) ShowError(warning);
            }
            finally { _listing = false; }
        }

        private void ShowError(string message)
        {
            _rulesField.IsVisible = FileName is null;
            _problem.Text = message;
            _problem.IsVisible = true;
        }

        private bool TryRead(out HighlightScheme? selected)
        {
            selected = null;
            _problem.IsVisible = false;
            _rulesField.IsVisible = true;
            if (FileName is not string file) return _style.SelectedIndex >= 0;
            try
            {
                selected = HighlightSchemes.Read(HighlightSchemes.Folder, file);
                _rulesField.IsVisible = selected.Rules is null;
                return true;
            }
            catch (Exception ex) when (HighlightSchemes.FileProblem(ex))
            {
                ShowError(L.T("Could not load {0}: {1}", file, ex.Message));
                return false;
            }
        }

        public bool TryStore(AppSettings settings)
        {
            // An editor may have changed the file while Settings was open.
            if (!TryRead(out var selected))
            {
                _problem.BringIntoView();
                return false;
            }
            settings.HighlightText = _style.SelectedIndex == 1;
            settings.HighlightSchemeFile = selected?.FileName;
            AppServices.OutputScheme = selected;
            return true;
        }
    }
}
