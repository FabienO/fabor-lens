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

// Watching the area for changes, and the image helpers that needs.
internal sealed partial class Controller
{
    // ----- Watching the area for changes -----

    private void MarkDirty()
    {
        _dirty = true;
        _lastChange = DateTime.UtcNow;
    }

    private bool IsAnimated(int tile) => _settings.IgnoreMovingParts && _tileActivity[tile] > 0.5;

    /// <summary>
    /// Compares two thumbnails tile by tile. Tiles that hardly ever stop changing (video,
    /// animated banners) are learned and left out, so they don't hold live mode up.
    /// </summary>
    private bool AreaChanged(byte[] now, byte[] before)
    {
        if (now.Length != before.Length) return true;
        int tileSize = SignatureSize / TilesPerSide;
        var tileDiff = new double[TileCount];
        for (int y = 0; y < SignatureSize; y++)
        {
            for (int x = 0; x < SignatureSize; x++)
            {
                int i = y * SignatureSize + x;
                tileDiff[(y / tileSize) * TilesPerSide + (x / tileSize)] += Math.Abs(now[i] - before[i]);
            }
        }

        int pixelsPerTile = tileSize * tileSize;
        int animated = 0;
        for (int t = 0; t < TileCount; t++)
        {
            tileDiff[t] /= pixelsPerTile;
            _tileActivity[t] = _tileActivity[t] * 0.9 + (tileDiff[t] > 3.0 ? 0.1 : 0.0);
            if (IsAnimated(t)) animated++;
        }

        // If most of the area looks animated it is really a long scroll, so ignore nothing.
        bool trustAnimated = animated <= TileCount / 2;
        double total = 0;
        int counted = 0;
        for (int t = 0; t < TileCount; t++)
        {
            if (trustAnimated && IsAnimated(t)) continue;
            total += tileDiff[t];
            counted++;
        }
        return counted > 0 && total / counted > ChangeThreshold;
    }

    private void OnWatchTick()
    {
        if (_selecting || _exporting || _overlay == null || _region == null) return;
        UpdatePeek();
        if (!FollowWindowStep()) return;
        if (_region is not Rectangle region) return;
        UpdateHover();

        // A one-off translation is running; it is checked against the screen when it finishes.
        if (_busy && !_live) return;

        byte[] signature;
        try
        {
            using Bitmap frame = Capture(region);
            signature = Signature(frame);
        }
        catch
        {
            return; // Capture can fail briefly, for example on the lock screen.
        }

        if (_lastSignature == null)
        {
            _lastSignature = signature;
            return;
        }

        bool changed = AreaChanged(signature, _lastSignature);
        _lastSignature = signature;
        if (changed)
        {
            // The page moved. Old translations would float over the wrong content, so remove them.
            _lastChange = DateTime.UtcNow;
            if (_live)
            {
                if (!_dirty)
                {
                    _dirty = true;
                    CancelPipeline();
                    _overlay.ClearBlocks();
                    _hasBlocks = false;
                }
            }
            else if (_hasBlocks)
            {
                _overlay.ClearBlocks();
                _hasBlocks = false;
                UpdateState("Cleared because the area changed. Translate again when ready.");
            }
        }
        else if (_live && _dirty && !_busy
                 && (DateTime.UtcNow - _lastChange).TotalMilliseconds >= _settings.LiveSettleMs
                 && (DateTime.UtcNow - _lastLiveRun).TotalMilliseconds >= _settings.LiveMinGapMs)
        {
            // The second test spaces live translations out, so fast scrolling cannot flood the translator.
            _lastLiveRun = DateTime.UtcNow;
            _dirty = false;
            _ = RunPipelineAsync();
        }
    }

    // ----- Image helpers -----

    private static Bitmap Capture(Rectangle region)
    {
        var bitmap = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.CopyFromScreen(region.Left, region.Top, 0, 0, region.Size, CopyPixelOperation.SourceCopy);
        }
        return bitmap;
    }

    /// <summary>A small greyscale thumbnail used to tell whether the area changed.</summary>
    private static byte[] Signature(Bitmap frame)
    {
        const int n = SignatureSize;
        using var small = new Bitmap(n, n, PixelFormat.Format24bppRgb);
        using (Graphics g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(frame, new Rectangle(0, 0, n, n));
        }

        BitmapData data = small.LockBits(new Rectangle(0, 0, n, n), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var raw = new byte[data.Stride * n];
            Marshal.Copy(data.Scan0, raw, 0, raw.Length);
            var signature = new byte[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * data.Stride + x * 3;
                    signature[y * n + x] = (byte)((raw[i] + raw[i + 1] * 2 + raw[i + 2]) / 4);
                }
            }
            return signature;
        }
        finally
        {
            small.UnlockBits(data);
        }
    }
}
