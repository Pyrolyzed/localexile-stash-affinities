using System.Text;
using System.Text.Json.Nodes;
using LocalExile.Client.Sdk;
using LocalExile.Client.Sdk.Engine;
using StashAffinitiesShared;

namespace StashAffinities.Client;

/// <summary>The editor's half in the game: a button beside the stash that opens it, and its messages to and from the server,
/// which keeps the rules and sends the items where they say.</summary>
public sealed class StashAffinitiesClientMod : IClientMod
{
    IClientContext? _context;
    Editor? _editor;
    Action<LocalExile.Client.Sdk.Protocol.ServerHandshake>? _joined;

    public void Load(IClientContext context)
    {
        _context = context;
        var editor = _editor = new Editor(Send, context.Game.Clipboard.SetText, context.Game.Clipboard.GetText, new Theme(context.Game.Overlay));
        context.TrackDisposable(context.Game.PacketObserver.ObserveRulesetPackets(Wire.Row, packet =>
        {
            if (packet.Direction == PacketDirection.ClientToServer) return;
            byte[] json = packet.Payload.ToArray();
            context.Scheduler.RunOnGameThread(() =>
            {
                try { if (Json.Parse(json) is JsonObject answer) editor.Receive(answer); }
                catch (Exception ex) { context.Logger.Error("Stash Affinities: an answer could not be read.", ex); }
            });
        }));
        // Every area joined shakes hands again, and it can be as another character, whose stash has rules of its own.
        _joined = _ => context.Scheduler.RunOnGameThread(editor.Reset);
        context.Net.HandshakeCompleted += _joined;
        context.TrackDisposable(context.Game.Overlay.RegisterRenderer("stashaffinities.editor", editor.Draw, priority: 30, drawWhenHidden: true));
        var guard = new MouseGuard(() => editor.KeepsClicks && context.Game.Overlay.GetState().WantCaptureMouse, context.Game.Input.IsMouseButtonDown);
        // Before any other mod's handler, so that every press is seen.
        context.TrackDisposable(context.Game.Input.OnMouse(guard.On, priority: int.MinValue, allowWhenTextInputFocused: true));
        context.TrackDisposable(context.Game.Overlay.RegisterTab(
            new OverlayTabDescriptor("stashaffinities", "Stash Affinities", "MODS", 60, "Rules for the stash tabs Ctrl+clicked items go to.", "stashaffinities"), draw =>
            {
                draw.TextWrapped("Your rules for the stash tabs Ctrl+clicked items go to.");
                if (draw.Button("Open the editor###open")) editor.Show();
            }));
        try
        {
            // The text is 148 wide in the game's button font.
            context.TrackDisposable(context.Game.Screens.RegisterSlotButton(ScreenSlot.StashExteriorRail, "stashaffinities.open", "Affinities", editor.Toggle,
                new SlotAttachmentOptions(Order: 90, Width: 184, Height: 44, Tooltip: "Stash Affinities: your own rules for the tabs items go to")));
        }
        catch (Exception ex) { context.Logger.Error("Stash Affinities: no button beside the stash; the editor is in the overlay's MODS tab.", ex); }
        context.Logger.Info("Stash Affinities: client half loaded.");
    }

    void Send(JsonObject request) =>
        _context?.Net.SendRaw(Wire.RequestOpcode, Wire.Request(Encoding.UTF8.GetBytes(request.ToJsonString())));

    public void Unload()
    {
        if (_context is { } context && _joined is not null) context.Net.HandshakeCompleted -= _joined;
        (_context, _editor, _joined) = (null, null, null);
    }
}
