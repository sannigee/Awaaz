using System.IO;
using System.Text;
using System.Windows;
using Awaaz.Core;
using Microsoft.Win32;

namespace Awaaz.Desktop;

public sealed class WpfPlatformActions : IPlatformActions
{
    public Task<string?> SaveTextFileAsync(string suggestedName, string text) =>
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var dialog = new SaveFileDialog
            {
                FileName = suggestedName,
                DefaultExt = ".txt",
                Filter = "Text file (*.txt)|*.txt|All files (*.*)|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dialog.ShowDialog(Application.Current.MainWindow) != true) return null;

            // UTF-8 with BOM so Notepad and Word open Urdu text correctly.
            File.WriteAllText(dialog.FileName, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return dialog.FileName;
        }).Task;
}
