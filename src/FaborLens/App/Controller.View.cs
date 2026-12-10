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

// How results are shown: overlay or side panel, peeking and the original-text bubble.
internal sealed partial class Controller
{
    // ----- Where translations are shown -----

    private bool PanelView => _settings.ViewMode == "panel";

    private PanelWindow EnsurePanel()
    {
        if (_panel == null)
        {
            _panel = new PanelWindow();
            Theme.Apply(_panel, Theme.IsDark(_settings.Theme));
        }
        return _panel;
    }

    /// <summary>Draws the translations over the text, or lists them in the side panel.</summary>
    private void ShowResults(List<TextBlockInfo> blocks)
    {
        if (_overlay == null) return;
        if (PanelView)
        {
            PanelWindow panel = EnsurePanel();
            if (!panel.IsVisible && _region is Rectangle region) panel.Place(region);
            panel.ShowBlocks(blocks);
        }
        else
        {
            _overlay.ShowBlocks(blocks);
        }
    }

    // ----- Looking at the original -----

    /// <summary>Hides the translations while the peek hotkey is held.</summary>
    private void StartPeek()
    {
        if (_overlay == null || _region == null) return;
        _peeking = true;
        _overlay.SetPeek(true);
    }

    /// <summary>Brings the translations back once the peek key has been let go.</summary>
    private void UpdatePeek()
    {
        if (!_peeking || (Native.GetAsyncKeyState((int)_peekKey) & 0x8000) != 0) return;
        _peeking = false;
        _overlay?.SetPeek(false);
    }

    // ----- Showing the original text -----

    private TextBlockInfo? BlockUnderCursor()
    {
        if (_region is not Rectangle region || !Native.GetCursorPos(out Native.POINT cursor)) return null;
        int x = cursor.X - region.Left, y = cursor.Y - region.Top;
        foreach (TextBlockInfo block in _shownBlocks)
        {
            if (block.Translation.Length > 0 && Rectangle.Inflate(block.Rect, 3, 3).Contains(x, y)) return block;
        }
        return null;
    }

    /// <summary>While Shift is held, shows the original text of the block under the mouse.</summary>
    private void UpdateHover()
    {
        if (_overlay == null) return;
        bool shift = (Native.GetAsyncKeyState(Native.VK_SHIFT) & 0x8000) != 0;
        _overlay.ShowOriginal(shift && _hasBlocks ? BlockUnderCursor() : null);
    }
}
