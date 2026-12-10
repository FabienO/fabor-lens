using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace FaborLens;

// Copying or saving the area as a picture.
internal sealed partial class Controller
{
    // ----- Copying or saving the area as a picture -----

    /// <summary>
    /// Captures the area exactly as it looks, translations included. The overlay is normally
    /// hidden from screen capture, so it is made capturable for a moment.
    /// </summary>
    private async Task<Bitmap?> CaptureWithTranslationsAsync()
    {
        if (_overlay == null || _region is not Rectangle region) return null;
        if (_exporting) return null;
        if (_busy)
        {
            Notify("Still translating. Try again in a moment.");
            return null;
        }

        _exporting = true; // pauses the change watcher, which would otherwise see the overlay
        try
        {
            _overlay.SetExportMode(true);
            await Task.Delay(150); // give Windows time to redraw with the overlay included
            return Capture(region);
        }
        catch (Exception ex)
        {
            Notify("Could not capture the area: " + ex.Message);
            return null;
        }
        finally
        {
            _overlay.SetExportMode(false);
            await Task.Delay(150);
            _exporting = false;
            UpdateState(); // restores the frame colour
        }
    }

    /// <summary>Copies the area, with its translations, to the clipboard as an image.</summary>
    public async void CopyImage()
    {
        if (_region == null) { Notify("Select an area first."); return; }
        using Bitmap? image = await CaptureWithTranslationsAsync();
        if (image == null) return;
        try
        {
            WF.Clipboard.SetImage(image);
            Notify("Copied the area to the clipboard as an image.");
        }
        catch (ExternalException)
        {
            Notify("The clipboard is busy. Try again.");
        }
    }

    /// <summary>Saves the area, with its translations, as a PNG or JPEG file.</summary>
    public async void SaveImage()
    {
        if (_region == null) { Notify("Select an area first."); return; }
        // Capture before the save dialog opens, because the dialog may cover the area.
        using Bitmap? image = await CaptureWithTranslationsAsync();
        if (image == null) return;

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save translated area",
            Filter = "PNG image (*.png)|*.png|JPEG image (*.jpg)|*.jpg",
            FileName = "Fabor Lens " + DateTime.Now.ToString("yyyy-MM-dd HHmmss"),
            DefaultExt = ".png",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            bool jpeg = dialog.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                     || dialog.FileName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);
            image.Save(dialog.FileName, jpeg ? ImageFormat.Jpeg : ImageFormat.Png);
            UpdateState("Saved " + Path.GetFileName(dialog.FileName) + ".");
        }
        catch (Exception ex)
        {
            Notify("Could not save the image: " + ex.Message);
        }
    }
}
