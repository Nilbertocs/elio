using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Elio.Core;
using Elio.UI.Terminal;

namespace Elio.UI;

public partial class MainView
{
    /// <summary>Adds a scheme to the choices in Settings without changing any open terminal.</summary>
    public async Task ImportHighlightSchemeAsync()
    {
        string title = L.T("Import a highlight scheme");
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage)
        {
            await Dialogs.ShowMessageAsync(title, L.T("The file picker is unavailable."));
            return;
        }

        string message;
        try
        {
            var json = new FilePickerFileType("JSON")
            {
                Patterns = ["*.json"], MimeTypes = ["application/json"], AppleUniformTypeIdentifiers = ["public.json"],
            };
            IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title, AllowMultiple = false, FileTypeFilter = [json],
            });
            if (files.Count == 0) return;

            using IStorageFile file = files[0];
            await using Stream source = await file.OpenReadAsync();
            HighlightScheme scheme = await CopyHighlightSchemeAsync(file.Name, source);
            message = L.T("Added {0}. Choose it under Output highlighting in Settings.", scheme.Name);
        }
        catch (Exception ex) when (HighlightSchemes.FileProblem(ex))
        {
            message = ErrorText.Of(ex);
        }
        await Dialogs.ShowMessageAsync(title, message);
    }

    internal static async Task<HighlightScheme> CopyHighlightSchemeAsync(string fileName, Stream source)
    {
        // A file picker can return a stream without a length. Read one byte beyond the limit to detect a larger file.
        var buffer = new byte[HighlightSchemes.MaxBytes + 1];
        int count = await source.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false);
        ReadOnlyMemory<byte> data = buffer.AsMemory(0, count);
        HighlightScheme scheme = HighlightSchemes.Parse(fileName, data);

        // Only a complete file should appear in Settings. A file added in the meantime must not be replaced.
        string folder = HighlightSchemes.Folder;
        PrivateFiles.CreateDirectory(folder);
        string temporary = Path.Combine(folder, Path.GetRandomFileName());
        FileStream copy = PrivateFiles.Open(temporary, FileMode.CreateNew);
        try
        {
            await using (copy) await copy.WriteAsync(data);
            File.Move(temporary, Path.Combine(folder, scheme.FileName));
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
        return scheme;
    }
}
