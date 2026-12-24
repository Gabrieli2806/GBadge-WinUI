using System.ComponentModel;
using G2806.Common.Mcp;

namespace GBadge.Windows.Services;

/// <summary>
/// The AI agent server (MCP) on http://127.0.0.1:47881/mcp, off until the user turns it on in Settings.
/// Agents can see the badges and the design, and send text, the current design or a blank screen.
/// They never edit or save the user's design: a sent text goes to the badge only.
/// </summary>
public static class BadgeMcp
{
    public const int Port = 47881;

    public static McpHost Host { get; } = Create();

    public static void Apply() => Host.Apply(SettingsService.Instance.Settings.McpEnabled);

    public static void SetEnabled(bool on)
    {
        SettingsService.Instance.Settings.McpEnabled = on;
        SettingsService.Instance.Save();
        Apply();
    }

    private static McpHost Create()
    {
        var host = new McpHost(new McpHostOptions
        {
            Name = "gbadge",
            Title = "GBadge",
            Version = AppInfo.Version.ToString(3),
            Port = Port,
            Instructions = () =>
                "GBadge sends text and pictures to an LED name badge (USB, Bluetooth or PL2303 serial). " +
                "Call get_badge first: it says which badge is connected and what the design in the app holds. " +
                "show_text sends one line of text to the badge without changing the user's design; " +
                "send_design sends the design as the user made it; clear_badge leaves the badge dark.",
            Log = AppLog.Write,
        });

        host.Tools.Add(new McpTool("get_badge", "Get badge",
            "The badges GBadge knows (the selected one receives sends; seen is false for a Bluetooth badge remembered " +
            "from before that has not been heard since GBadge started, so it may be off), whether a send is running, and the " +
            "design open in the app (8 message slots, empty ones left out). Returns JSON.",
            GetBadgeAsync)
        { ReadOnly = true });

        host.Tools.Add(new McpTool("show_text", "Show text",
            "Sends one line of text to the selected badge, replacing what it shows. The user's design in the app " +
            "is not changed. Uses the built-in 7-row pixel font; emoji codes such as :heart: and :star: work. " +
            "Effects a badge lacks play as its nearest one.",
            ShowTextAsync)
        { Idempotent = true });

        host.Tools.Add(new McpTool("send_design", "Send design",
            "Sends the design open in the app (all non-empty slots, with its brightness) to the selected badge, " +
            "as the Send button does.",
            SendDesignAsync)
        { Idempotent = true });

        host.Tools.Add(new McpTool("clear_badge", "Clear badge",
            "Replaces everything on the selected badge with one dark message (the firmware has no real erase).",
            ClearAsync)
        { Destructive = true, Idempotent = true });

        return host;
    }

    // Badges and the design are edited on the UI thread; the tools read and send from there too.

    private static Task<object> GetBadgeAsync() => UiThread.RunAsync<object>(() =>
    {
        var service = BadgeConnectionService.Instance;
        var selected = service.Selected;
        var project = ProjectService.Instance;
        return new
        {
            badges = service.Targets.Select(t => new
            {
                id = t.Id,
                name = t.Name,
                detail = t.Detail,
                link = t.Link.ToString(),
                format = t.Format.ToString(),
                problem = t.Problem,
                seen = t.Seen,
                selected = t.Id == selected?.Id,
            }).ToArray(),
            sending = service.IsSending,
            bluetoothScanning = service.IsScanning,
            design = new
            {
                name = project.DisplayName,
                unsavedChanges = project.IsDirty,
                brightness = project.Current.Brightness,
                messages = project.Current.Messages
                    .Select((m, i) => (m, slot: i + 1))
                    .Where(x => x.m.HasContent)
                    .Select(x => new
                    {
                        x.slot,
                        kind = x.m.Kind.ToString(),
                        text = x.m.Kind == ContentKind.Text ? x.m.Text : null,
                        mode = x.m.Mode.ToString(),
                        speed = x.m.Speed,
                        flash = x.m.Flash,
                        border = x.m.Border,
                    }).ToArray(),
            },
        };
    });

    private static Task<string> ShowTextAsync(
        [Description("Text to show, 1 to 250 characters")] string text,
        [Description("Effect: ScrollLeft, ScrollRight, ScrollUp, ScrollDown, Still, Animation, DropDown, Curtain or Laser. Default ScrollLeft")] string mode = "ScrollLeft",
        [Description("Speed 1 (slow) to 8 (fast). Default 5")] int speed = 5,
        [Description("Blink the message. Default false")] bool flash = false,
        [Description("Moving dotted frame around the message. Default false")] bool border = false,
        [Description("Lit background with dark letters. Default false")] bool invert = false,
        [Description("25, 50, 75 or 100 (only USB and Bluetooth badges). Default: the design's brightness")] int? brightness = null,
        CancellationToken cancel = default)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) throw new McpToolException("INVALID_ARGUMENT: text is empty.");
        if (text.Length > 250) throw new McpToolException("INVALID_ARGUMENT: text is longer than 250 characters.");
        if (!Enum.TryParse<BadgeMode>(mode, ignoreCase: true, out var effect) || !Enum.IsDefined(effect))
            throw new McpToolException($"INVALID_ARGUMENT: unknown mode '{mode}'. Use one of: {string.Join(", ", Enum.GetNames<BadgeMode>())}.");
        if (speed is < BadgeMessage.MinSpeed or > BadgeMessage.MaxSpeed)
            throw new McpToolException("INVALID_ARGUMENT: speed must be 1 to 8.");
        if (brightness is not null and not (25 or 50 or 75 or 100))
            throw new McpToolException("INVALID_ARGUMENT: brightness must be 25, 50, 75 or 100.");

        var message = new BadgeMessage { Text = text, Mode = effect, Speed = speed, Flash = flash, Border = border, Invert = invert };
        return SendAsync(() => new[] { BadgeComposer.ToSlot(message) }, brightness, $"Sent \"{text}\"", cancel);
    }

    private static Task<string> SendDesignAsync(CancellationToken cancel = default)
        => SendAsync(() =>
        {
            var slots = BadgeComposer.Compose(ProjectService.Instance.Current).Slots;
            if (slots.Count == 0) throw new McpToolException("EMPTY_DESIGN: The design has no messages. Use show_text instead.");
            return slots;
        }, null, "Sent the design", cancel);

    private static Task<string> ClearAsync(CancellationToken cancel = default)
        => SendAsync(BadgeComposer.Blank, null, "The badge is dark", cancel);

    private static Task<string> SendAsync(Func<IReadOnlyList<SlotPayload>> slots, int? brightness, string done, CancellationToken cancel)
        => UiThread.RunAsync(async () =>
        {
            var service = BadgeConnectionService.Instance;
            var target = service.Selected
                ?? throw new McpToolException(BadgeAgentErrors.Text(BadgeError.NoBadge));
            if (target.Problem is not null) throw new McpToolException(BadgeAgentErrors.Text(BadgeError.Driver));
            try
            {
                await service.SendAsync(slots(), brightness ?? ProjectService.Instance.Current.Brightness, null, cancel);
            }
            catch (BadgeException ex)
            {
                // Its own text is for the user, in the user's language.
                throw new McpToolException(BadgeAgentErrors.Text(ex.Error, ex.Format));
            }
            return $"{done} to {target.Name}.";
        });
}
