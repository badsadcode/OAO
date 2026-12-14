using System.Text.Json.Nodes;
using System.Windows.Threading;
using OAO.Engine;

namespace OAO;

// M2b: editing in the preview. The native preview window reports mouse and keys, the engine does the maths and
// moves the items, and this glue keeps the web UI (Sources selection, Properties numbers) in step.
public sealed partial class MainWindow
{
    // While dragging, the UI's numbers follow at ~10 per second; the full save happens when the mouse is released.
    private readonly DispatcherTimer _editTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    private void WirePreviewEditing()
    {
        if (_previewHost is not { } ph) return;
        _editTimer.Tick += (_, _) => { _editTimer.Stop(); PostState(); };

        ph.MouseDown += (x, y, keys) =>
        {
            if (_engine == null) return;
            var (w, h) = ph.ClientSize;
            _engine.EditMouseDown(x, y, w, h, keys);
        };
        ph.MouseMove += (x, y, keys) =>
        {
            if (_engine == null) return;
            var (w, h) = ph.ClientSize;
            ph.Cursor = _engine.EditMouseMove(x, y, w, h, keys);
        };
        ph.MouseUp += () => _engine?.EditMouseUp();
        ph.MouseLeave += () => _engine?.EditMouseLeave();
        ph.DoubleClick += (_, _) =>
        {
            if (_engine?.SelectedItem is { } id) Post(new { type = "previewOpen", scene = _engine.CurrentSceneUuid, id });
        };
        ph.KeyDown += OnPreviewKey;
        ph.Failed += ex => ObsLog_Write(LogLevel.Error, $"[OAO] preview input failed: {ex}");
    }

    private void WireEngineEditing(ObsEngine engine)
    {
        engine.SelectionChanged += id => Post(new { type = "previewSelect", scene = engine.CurrentSceneUuid, id });
        engine.ItemEdited += final =>
        {
            if (final) { _editTimer.Stop(); SceneChanged(); }
            else if (!_editTimer.IsEnabled) _editTimer.Start();
        };
    }

    private bool OnPreviewKey(int vk, EditKeys keys)
    {
        if (_engine == null) return false;
        var step = keys.HasFlag(EditKeys.Shift) ? 10 : 1;
        switch (vk)
        {
            case 0x25: _engine.EditNudge(-step, 0); return true; // ←
            case 0x26: _engine.EditNudge(0, -step); return true; // ↑
            case 0x27: _engine.EditNudge(step, 0); return true;  // →
            case 0x28: _engine.EditNudge(0, step); return true;  // ↓
            case 0x1B: // Esc: cancel the drag, or else drop the selection
                if (!_engine.EditCancel() && _engine.SelectedItem != null)
                {
                    _engine.EditSelect(null, null);
                    Post(new { type = "previewSelect", scene = _engine.CurrentSceneUuid, id = (long?)null });
                }
                return true;
            case 0x2E: // Delete: the UI asks "are you sure" and removes it, same as the Sources button
                if (_engine.SelectedItem != null && !_engine.IsDragging) Post(new { type = "previewDelete" });
                return true;
            default:
                return false;
        }
    }

    private void OnSelectItem(JsonObject msg) => _engine?.EditSelect((string?)msg["scene"], (long?)msg["id"]);
}
