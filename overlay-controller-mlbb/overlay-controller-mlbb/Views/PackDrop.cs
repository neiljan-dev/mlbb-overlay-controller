using System.IO;
using System.Windows;
using MlbbOverlay.ViewModels;

namespace MlbbOverlay.Views;

internal static class PackDrop
{
    public static void Attach(FrameworkElement view)
    {
        view.AllowDrop = true;
        view.PreviewDragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Effects = PathFor(view, e) != null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        view.PreviewDrop += async (_, e) =>
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Handled = true;
            if (view.DataContext is PackImportViewModel library && PathFor(view, e) is string file)
                await library.ImportFileAsync(file);
        };
    }

    private static string? PathFor(FrameworkElement view, DragEventArgs e) =>
        view.DataContext is PackImportViewModel { IsBusy: false } &&
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files &&
        Path.GetExtension(files[0]).Equals(".mlbbpack", StringComparison.OrdinalIgnoreCase) ? files[0] : null;
}