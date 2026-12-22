using System.Drawing.Text;
using System.Globalization;
using System.Text;
using BeijingTimeOverlay;

// Properties that must hold for every input, checked with generated input or,
// where the domain is small enough, exhaustively. Each guards a bug that was
// fixed before (version in brackets) or an invariant the code relies on.
//
// The default seed is fixed so CI is repeatable. To search further:
//   dotnet run --project tests/BeijingTimeOverlay.Tests -c Release -- --seed 7 --cases 200000
internal static class Properties
{
    private const int MinDpi = 96;
    private const int MaxDpi = 480;

    // A settings.json that exists but is damaged.
    private static readonly string UnreadableSettings =
        Path.Combine(AppContext.BaseDirectory, "property-unreadable-" + Guid.NewGuid().ToString("N") + ".json");

    private static int _seed = 20261222;
    private static int _cases = 5000;

    public static void Run(string[] args)
    {
        _seed = Option(args, "--seed", _seed);
        _cases = Option(args, "--cases", _cases);

        ForEachDpi("[1.1.2] Layout is scaled once from logical sizes and never clips", LayoutFits());
        ForEachDpi("[1.1.2] Any distance from the corner survives saving and restoring", DistanceRoundTrips);
        ForAll("[1.1.2] The whole clock is on the chosen display", ClockIsVisible);
        ForAll("[1.1.2] A dragged position survives saving and restoring", DraggedPositionRoundTrips);
        ForAll("[1.1.2] Display changes never move the clock once the displays are back", SurvivesDisplayChanges);
        ForAll("[1.1.2] The chosen display does not depend on enumeration order", SelectionIgnoresOrder);
        ForAll("[1.1.2] Only a fully visible clock near the corner is a legacy corner", LegacyCornerIsVisibleCorner);
        ForAll("[1.2.0] The preview card is visible and never covers the clock", CardDoesNotCoverClock);
        AllHoverSequences();
        ForAll("[1.2.0] The preview shows after 300 ms of uninterrupted hovering", HoverMatchesHistory);
        AllPointerStates();
        ForAll("[Unreleased] Only windows that can receive the pointer block hovering", CoverIgnoresOtherStyles);
        ForAll("[1.3.0] Diagnostics keep every transition and a one-second heartbeat", GateKeepsTransitions);
        ForAll("[1.3.0] Log rotation is bounded and keeps the newest whole records", RotationKeepsNewestRecords, 100);
        ForAll("[1.0.0] Beijing time is UTC+8 and Pacific text matches its offset", TimesMatchOffsets);
        File.WriteAllText(UnreadableSettings, "{");
        try
        {
            ForAll("[Unreleased] Starting the program respects the startup choice", StartupChoiceIsRespected);
        }
        finally
        {
            File.Delete(UnreadableSettings);
        }
        UnreadableSettingsAreNotAFirstRun();
        ForAll("[1.0.0] Settings survive saving, and damaged files never stop the clock", SettingsAreRobust, 300);
    }

    // Returns a description of the violation, or null if the property holds.
    private static void ForAll(string name, Func<Random, string?> property, int? cases = null)
    {
        var count = Math.Max(1, (int)((long)(cases ?? 5000) * _cases / 5000));
        for (var index = 0; index < count; index++)
        {
            // Every case has its own seed, so one failure can be replayed alone.
            var seed = unchecked(_seed + index);
            var violation = property(new Random(seed));
            if (violation is not null)
            {
                Program.Check(false, $"{name}: {violation} (replay with --seed {seed} --cases 1)");
            }
        }

        Program.Check(true, name);
    }

    private static void ForEachDpi(string name, Func<int, string?> property)
    {
        for (var dpi = MinDpi; dpi <= MaxDpi; dpi++)
        {
            var violation = property(dpi);
            Program.Check(violation is null, $"{name}: {violation} at {dpi} DPI");
        }
    }

    private static int Option(string[] args, string name, int fallback)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length
            ? int.Parse(args[index + 1], CultureInfo.InvariantCulture)
            : fallback;
    }

    private static Func<int, string?> LayoutFits()
    {
        OverlayLayout? previous = null;
        return dpi =>
        {
            var layout = OverlayGeometry.LayoutForDpi(dpi);
            var scale = dpi / 96f;
            if (Math.Abs(layout.ClientSize.Width - 84 * scale) > 0.51 || Math.Abs(layout.ClientSize.Height - 48 * scale) > 0.51)
                return $"size {layout.ClientSize} is not the scaled logical size";
            if (previous is { } smaller && (layout.ClientSize.Width < smaller.ClientSize.Width || layout.FontPixels <= smaller.FontPixels))
                return "a higher scale made the clock smaller";
            previous = layout;

            using var image = new Bitmap(1, 1);
            using var graphics = Graphics.FromImage(image);
            graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using var font = new Font("Segoe UI", layout.FontPixels, FontStyle.Regular, GraphicsUnit.Pixel);
            using var format = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap };
            var lineHeight = font.GetHeight(graphics);
            if (layout.TimeTop + lineHeight >= layout.DateTop) return "time and date overlap";
            if (layout.DateTop + lineHeight > layout.ClientSize.Height) return "date is cut off at the bottom";
            foreach (var text in new[] { "2026/10/10", "2026/12/28", "2088/12/28", "20:08:08" })
            {
                if (graphics.MeasureString(text, font, PointF.Empty, format).Width > layout.ClientSize.Width - 2 * layout.PaddingX)
                    return $"{text} is wider than the clock";
            }
            return null;
        };
    }

    // Exhaustive: every pixel distance on displays up to 16K wide.
    private static string? DistanceRoundTrips(int dpi)
    {
        var size = OverlayGeometry.LayoutForDpi(dpi).ClientSize;
        var screen = new Rectangle(-3840, -1600, 15360 + size.Width, 15360 + size.Height);
        for (var distance = 0; distance <= 15360; distance++)
        {
            var location = new Point(screen.Left + distance, screen.Top + distance);
            var offsets = OverlayGeometry.OffsetsForPosition(location, size, screen, dpi);
            var restored = OverlayGeometry.PositionFromOffsets(screen, size, dpi, offsets.Right, offsets.Bottom);
            if (restored != location) return $"{location} came back as {restored}";
        }
        return null;
    }

    private static string? ClockIsVisible(Random random)
    {
        var displays = Displays(random);
        var saved = random.Next(4) == 0 ? "unplugged" : random.Next(5) == 0 ? null : Pick(random, displays).Id;
        double right = Offset(random), bottom = Offset(random);
        var placement = OverlayGeometry.Place(displays, saved, random.Next(2) == 0, right, bottom);
        var clock = new Rectangle(placement.Location, placement.Layout.ClientSize);
        if (!displays.Contains(placement.Display)) return "chose a display that is not connected";
        if (placement.Layout != OverlayGeometry.LayoutForDpi(placement.Display.Dpi)) return "layout uses another display's scale";
        if (!placement.Display.Bounds.Contains(clock)) return $"{clock} is outside {placement.Display.Bounds} for offsets {right}, {bottom}";
        // Unusable offsets mean the corner, not an arbitrary visible place.
        return !double.IsFinite(right) && clock.Right != placement.Display.Bounds.Right ||
               !double.IsFinite(bottom) && clock.Bottom != placement.Display.Bounds.Bottom
            ? $"offsets {right}, {bottom} put {clock} away from the corner of {placement.Display.Bounds}"
            : null;
    }

    private static string? DraggedPositionRoundTrips(Random random)
    {
        var display = Pick(random, Displays(random));
        var size = OverlayGeometry.LayoutForDpi(display.Dpi).ClientSize;
        var dropped = new Point(Coordinate(random), Coordinate(random));
        var visible = OverlayGeometry.ClampLocation(dropped, size, display.Bounds);
        if (!display.Bounds.Contains(new Rectangle(visible, size))) return $"{dropped} was clamped to {visible}, outside {display.Bounds}";
        // Rectangle.Contains overflows for extreme coordinates, so compare as long.
        var alreadyVisible = dropped.X >= display.Bounds.Left && dropped.Y >= display.Bounds.Top &&
            (long)dropped.X + size.Width <= display.Bounds.Right && (long)dropped.Y + size.Height <= display.Bounds.Bottom;
        if (alreadyVisible && visible != dropped)
            return $"visible position {dropped} was moved to {visible}";
        var offsets = OverlayGeometry.OffsetsForPosition(dropped, size, display.Bounds, display.Dpi);
        var restored = OverlayGeometry.PositionFromOffsets(display.Bounds, size, display.Dpi, offsets.Right, offsets.Bottom);
        return restored == visible ? null : $"{visible} came back as {restored} on {display}";
    }

    private static string? SurvivesDisplayChanges(Random random)
    {
        var original = Displays(random);
        var screen = Pick(random, original);
        var size = OverlayGeometry.LayoutForDpi(screen.Dpi).ClientSize;
        var dropped = new Point(
            random.Next(screen.Bounds.Left, screen.Bounds.Right - size.Width + 1),
            random.Next(screen.Bounds.Top, screen.Bounds.Bottom - size.Height + 1));
        var (right, bottom) = OverlayGeometry.OffsetsForPosition(dropped, size, screen.Bounds, screen.Dpi);
        OverlayPlacement Place(OverlayDisplay[] displays) =>
            OverlayGeometry.Place(displays, screen.Id, screen.IsPrimary, right, bottom);

        var unplugged = original.Where(display => display.Id != screen.Id).ToArray();
        if (!screen.IsPrimary && unplugged.Length > 0)
        {
            var fallback = Place(unplugged);
            var corner = new Rectangle(fallback.Location, fallback.Layout.ClientSize);
            if (!fallback.Display.IsPrimary) return "an unplugged display did not fall back to the primary one";
            if (corner.Right != fallback.Display.Bounds.Right || corner.Bottom != fallback.Display.Bounds.Bottom)
                return $"fallback {corner} is not in the corner of {fallback.Display.Bounds}";
        }

        // Rescaling and moving the display must keep the logical distance.
        var changed = screen with { Dpi = Dpi(random, screen.Bounds.Size), Bounds = screen.Bounds with { X = random.Next(-9000, 9000) } };
        var rescaled = Place(original.Select(display => display.Id == screen.Id ? changed : display).ToArray());
        if (!changed.Bounds.Contains(new Rectangle(rescaled.Location, rescaled.Layout.ClientSize))) return "rescaling pushed the clock off-screen";
        var restored = Place(original).Location;
        return restored == dropped ? null : $"{dropped} came back as {restored} on {screen}";
    }

    private static string? SelectionIgnoresOrder(Random random)
    {
        var displays = Displays(random);
        var saved = random.Next(3) == 0 ? "unplugged" : Pick(random, displays).Id;
        var followPrimary = random.Next(2) == 0;
        var chosen = OverlayGeometry.SelectDisplay(displays, saved.ToLowerInvariant(), followPrimary);
        var expected = displays.FirstOrDefault(display => !followPrimary && display.Id == saved, displays.Single(display => display.IsPrimary));
        if (chosen != expected) return $"chose {chosen.Id}, expected {expected.Id}";
        var shuffled = displays.ToArray();
        random.Shuffle(shuffled);
        return OverlayGeometry.SelectDisplay(shuffled, saved, followPrimary) == chosen ? null : "another order chose another display";
    }

    private static string? LegacyCornerIsVisibleCorner(Random random)
    {
        var display = Pick(random, Displays(random));
        var tolerance = 32 * display.Dpi / 96d;
        var window = new Rectangle(
            display.Bounds.Right - 92 - random.Next(-150, 300),
            display.Bounds.Bottom - 51 - random.Next(-150, 300), 92, 51);
        var fullyVisible = window.Left >= display.Bounds.Left && window.Top >= display.Bounds.Top &&
            window.Right <= display.Bounds.Right && window.Bottom <= display.Bounds.Bottom;
        var expected = fullyVisible && display.Bounds.Right - window.Right <= tolerance &&
            display.Bounds.Bottom - window.Bottom <= tolerance;
        return OverlayGeometry.IsLegacyClockCorner(window, display.Bounds, display.Dpi) == expected
            ? null
            : $"{window} on {display}";
    }

    private static string? CardDoesNotCoverClock(Random random)
    {
        var display = Pick(random, Displays(random));
        var scale = display.Dpi / 96d;
        var bar = (int)(random.Next(0, 73) * scale);
        var screen = display.Bounds;
        var work = random.Next(4) switch
        {
            0 => Rectangle.FromLTRB(screen.Left, screen.Top, screen.Right, screen.Bottom - bar),
            1 => Rectangle.FromLTRB(screen.Left, screen.Top + bar, screen.Right, screen.Bottom),
            2 => Rectangle.FromLTRB(screen.Left + bar, screen.Top, screen.Right, screen.Bottom),
            _ => Rectangle.FromLTRB(screen.Left, screen.Top, screen.Right - bar, screen.Bottom),
        };
        var size = OverlayGeometry.LayoutForDpi(display.Dpi).ClientSize;
        var clock = new Rectangle(new Point(
            random.Next(screen.Left, screen.Right - size.Width + 1),
            random.Next(screen.Top, screen.Bottom - size.Height + 1)), size);
        var card = OverlayGeometry.PacificCardBounds(clock, work, display.Dpi);
        if (!work.Contains(card)) return $"card {card} is outside {work}";
        if (card.Size != OverlayGeometry.PacificCardSize(display.Dpi)) return $"card {card.Size} was shrunk at {display.Dpi} DPI";
        return card.IntersectsWith(clock) ? $"card {card} covers clock {clock} in {work} at {display.Dpi} DPI" : null;
    }

    // Exhaustive: every way 12 consecutive 100 ms polls can turn out.
    private static void AllHoverSequences()
    {
        for (var bits = 0; bits < 1 << 12; bits++)
        {
            var state = new HoverPreviewState();
            var streak = 0;
            for (var poll = 0; poll < 12; poll++)
            {
                var eligible = (bits >> poll & 1) != 0;
                streak = eligible ? streak + 1 : 0;
                if (state.Update(eligible, 5000 + poll * 100) != streak >= 4)
                    Program.Check(false, $"[1.2.0] Hover sequence {Convert.ToString(bits, 2)} is wrong at poll {poll}");
            }
        }
        Program.Check(true, "[1.2.0] All hover sequences");
    }

    private static string? HoverMatchesHistory(Random random)
    {
        var state = new HoverPreviewState();
        long now = random.Next(), since = -1;
        for (var step = 0; step < 40; step++)
        {
            now += random.Next(0, 250);
            var action = random.Next(10);
            if (action == 0)
            {
                state.Reset();
                since = -1;
                continue;
            }
            var eligible = action > 2;
            since = !eligible ? -1 : since < 0 ? now : since;
            var expected = eligible && now - since >= 300;
            if (state.Update(eligible, now) != expected) return $"step {step}: expected visible={expected} after {now - since} ms";
        }
        return null;
    }

    // Exhaustive: every combination of pointer checks and held buttons.
    private static void AllPointerStates()
    {
        for (var bits = 0; bits < 16; bits++)
        {
            bool cursor = (bits & 1) != 0, released = (bits & 2) != 0, inside = (bits & 4) != 0, exposed = (bits & 8) != 0;
            var sample = HoverInput.SamplePointer(cursor ? new Point(1, 2) : null, () => !released, _ => inside, _ => exposed);
            Program.Check(sample.Eligible == (cursor && released && inside && exposed), $"[1.2.1] Pointer state {bits}");
        }

        for (var held = 0; held < 32; held++)
        {
            var keys = new[] { 1, 2, 4, 5, 6 };
            // The low bit is stale history from before the clock was running.
            short Read(int key) => (short)(1 | ((held >> Array.IndexOf(keys, key) & 1) != 0 ? 0x8000 : 0));
            Program.Check(HoverInput.AnyMouseButtonDown(key => unchecked(Read(key))) == (held != 0), $"[1.2.1] Held buttons {held}");
        }
    }

    private static string? CoverIgnoresOtherStyles(Random random)
    {
        const long layered = 0x00080000, clickThrough = 0x00000020;
        var style = random.NextInt64(0, 1L << 32);
        byte? alpha = random.Next(3) switch { 0 => null, 1 => 0, _ => (byte)random.Next(256) };
        var passesPointer = (style & layered) != 0 && ((style & clickThrough) != 0 || alpha == 0);
        return HoverInput.CanCoverPointer(style, alpha) == !passesPointer ? null : $"style 0x{style:X8}, alpha {alpha}";
    }

    private static string? GateKeepsTransitions(Random random)
    {
        var gate = new HoverDebugGate();
        var last = new Dictionary<string, (string State, long At)>();
        long now = random.Next();
        for (var step = 0; step < 60; step++)
        {
            now += random.Next(0, 600);
            var category = Pick(random, new[] { "hover", "menu", "drag" });
            var state = Pick(random, new[] { "a", "b" });
            var expected = !last.TryGetValue(category, out var previous) || previous.State != state || now - previous.At >= 1000;
            if (gate.ShouldWrite(category, state, now) != expected) return $"step {step}: {category}={state}, expected write={expected}";
            if (expected) last[category] = (state, now);
        }
        return null;
    }

    private static string? RotationKeepsNewestRecords(Random random)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "property-log-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "hover-debug.log");
            var limit = random.Next(20, 200);
            var history = new StringBuilder();
            for (var step = 0; step < 15; step++)
            {
                var record = $"{step}:" + new string(Pick(random, new[] { 'x', '甲' }), random.Next(0, 70)) + "\n";
                HoverDebugLog.AppendBounded(path, record, limit);
                if (Encoding.UTF8.GetByteCount(record) <= limit) history.Append(record);
                if (history.Length == 0) continue;
                var current = File.ReadAllText(path);
                var backup = File.Exists(path + ".1") ? File.ReadAllText(path + ".1") : string.Empty;
                if (Encoding.UTF8.GetByteCount(current) > limit || Encoding.UTF8.GetByteCount(backup) > limit) return $"step {step} exceeded {limit} bytes";
                var kept = backup + current;
                if (!history.ToString().EndsWith(kept, StringComparison.Ordinal)) return $"step {step} lost or reordered records";
                if (kept.Length < history.Length && history[history.Length - kept.Length - 1] != '\n') return $"step {step} split a record";
            }
            return null;
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string? TimesMatchOffsets(Random random)
    {
        // Both zones have used their current rules since 2007.
        var start = new DateTimeOffset(2008, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var utc = start.AddSeconds(random.NextInt64(0, 90L * 365 * 86400));
        var beijingZone = TimeZoneInfo.FindSystemTimeZoneById("China Standard Time");
        var pacificZone = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
        if (TimeZoneInfo.ConvertTime(utc, beijingZone).DateTime != utc.UtcDateTime.AddHours(8)) return $"{utc:O} is not UTC+8 in Beijing";

        // US rule: second Sunday of March 10:00 UTC to first Sunday of November 09:00 UTC.
        DateTime Sunday(int month, int nth)
        {
            var first = new DateTime(utc.Year, month, 1);
            return first.AddDays((7 - (int)first.DayOfWeek) % 7 + 7 * (nth - 1));
        }
        var daylight = utc.UtcDateTime >= Sunday(3, 2).AddHours(10) && utc.UtcDateTime < Sunday(11, 1).AddHours(9);
        var pacific = utc.UtcDateTime.AddHours(daylight ? -7 : -8);
        var beijing = utc.UtcDateTime.AddHours(8);
        const string weekdays = "日一二三四五六";
        var expected = new PacificTimeText(
            $"{pacific.Hour:00}:{pacific.Minute:00}:{pacific.Second:00}", $"{pacific.Year}/{pacific.Month}/{pacific.Day}",
            daylight ? "PDT" : "PST", "星期" + weekdays[(int)pacific.DayOfWeek], "星期" + weekdays[(int)beijing.DayOfWeek]);
        var actual = PacificTimeText.FromUtc(utc, pacificZone, beijingZone);
        return actual == expected ? null : $"{utc:O} gave {actual}, expected {expected}";
    }

    // Any mix of launching, moving the exe, using the menu item, other programs
    // removing the entry, a read-only registry and unreadable settings.
    private static string? StartupChoiceIsRespected(Random random)
    {
        var world = new StartupWorld(random.Next(2) == 0);
        for (var step = 0; step < 25; step++)
        {
            var before = world.Command;
            var valid = before is not null && world.Files.Contains(world.CommandPath!);
            world.RegistryWritable = random.Next(5) > 0;
            switch (random.Next(6))
            {
                case 0 or 1:
                    world.Launch();
                    if (world.UserTurnedOff && world.Command is not null) return $"{world.Log}: startup came back after being turned off";
                    if (valid && world.Command != before) return $"{world.Log}: a working entry was changed";
                    if (!world.RegistryWritable) break;
                    if (world.Command is not null && !world.Files.Contains(world.CommandPath!)) return $"{world.Log}: the entry still points nowhere";
                    if (world.Command is null && !world.UserTurnedOff && !world.SettingsLost) return $"{world.Log}: startup was not turned on by default";
                    break;
                case 2:
                    world.MoveExe(random.Next(4));
                    break;
                case 3 when world.Launched:
                    if (world.Toggle() && world.Command is null == before is null) return $"{world.Log}: the menu item did nothing";
                    break;
                case 4:
                    world.RemoveEntry();
                    break;
                case 5 when random.Next(3) == 0:
                    world.LoseSettings(UnreadableSettings);
                    break;
            }
        }
        return null;
    }

    private static void UnreadableSettingsAreNotAFirstRun()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "property-startup-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Program.Check(!SettingsStore.Load(path).StartupConfigured, "[Unreleased] No settings file means a first run");
            Program.Check(!SettingsStore.Load(Path.Combine(path, "missing", "settings.json")).StartupConfigured,
                "[Unreleased] No settings directory means a first run");
            foreach (var failure in new Exception[] { new UnauthorizedAccessException(), new IOException() })
            {
                Program.Check(SettingsStore.Load(path, _ => throw failure).StartupConfigured,
                    $"[Unreleased] {failure.GetType().Name} is not a first run");
            }
            foreach (var content in new[] { "", "{", "null", "[]", "{\"TopMost\":1}" })
            {
                File.WriteAllText(path, content);
                Program.Check(SettingsStore.Load(path).StartupConfigured, $"[Unreleased] Damaged settings '{content}' are not a first run");
            }

            SettingsStore.Save(new OverlaySettings { StartupConfigured = true }, path);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Program.Check(SettingsStore.Load(path).StartupConfigured, "[Unreleased] Locked settings are not a first run");
            }

            File.WriteAllText(path, "{\"RightOffsetDip\":1e999,\"BottomOffsetDip\":-1e999,\"TopMost\":false}");
            var settings = SettingsStore.Load(path);
            Program.Check(settings is { RightOffsetDip: null, BottomOffsetDip: null, TopMost: false },
                "[Unreleased] Infinite offsets are dropped without losing other settings");
            SettingsStore.Save(settings, path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string? SettingsAreRobust(Random random)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "property-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var settings = new OverlaySettings
            {
                Left = random.Next(3) == 0 ? null : random.Next(int.MinValue, int.MaxValue),
                Top = random.Next(int.MinValue, int.MaxValue),
                MonitorId = Pick(random, new[] { null, "", @"\\?\DISPLAY#BOE0B11#4&1", "显示器\"1\"" }),
                FollowPrimaryScreen = random.Next(2) == 0,
                RightOffsetDip = random.Next(3) == 0 ? null : random.NextDouble() * 5000,
                BottomOffsetDip = random.NextDouble() / 3,
                TopMost = random.Next(2) == 0,
                ClickThrough = random.Next(2) == 0,
                HideWhenFullscreen = random.Next(2) == 0,
                ShowPacificTimeOnHover = random.Next(2) == 0,
                StartWithWindows = random.Next(2) == 0,
                StartupConfigured = random.Next(2) == 0,
            };
            SettingsStore.Save(settings, path);
            var restored = SettingsStore.Load(path);
            foreach (var property in typeof(OverlaySettings).GetProperties())
            {
                object? before = property.GetValue(settings), after = property.GetValue(restored);
                if (!Equals(before, after)) return $"{property.Name} was saved as {before} and loaded as {after}";
            }

            // Truncate, overwrite, insert and delete bytes, as a crash or an editor might.
            var bytes = File.ReadAllBytes(path).ToList();
            for (var edits = random.Next(1, 4); edits > 0 && bytes.Count > 0; edits--)
            {
                var at = random.Next(bytes.Count);
                switch (random.Next(4))
                {
                    case 0: bytes.RemoveRange(at, bytes.Count - at); break;
                    case 1: bytes[at] = (byte)random.Next(256); break;
                    case 2: bytes.Insert(at, (byte)Pick(random, "{}[]\",:0e.-ntf".ToCharArray())); break;
                    default: bytes.RemoveAt(at); break;
                }
            }
            File.WriteAllBytes(path, bytes.ToArray());
            try
            {
                SettingsStore.Save(SettingsStore.Load(path), path);
            }
            catch (Exception exception)
            {
                return $"{exception.GetType().Name} for {Encoding.UTF8.GetString(bytes.ToArray())}";
            }
            return null;
        }
        finally
        {
            File.Delete(path);
        }
    }

    // One to four displays with unique ids and exactly one primary.
    private static OverlayDisplay[] Displays(Random random)
    {
        var sizes = new[] { new Size(1024, 768), new Size(1366, 768), new Size(1920, 1080), new Size(2560, 1440), new Size(2560, 1600), new Size(3840, 2160), new Size(7680, 4320) };
        var count = random.Next(1, 5);
        var primary = random.Next(count);
        return Enumerable.Range(0, count).Select(index =>
        {
            var size = random.Next(4) == 0 ? new Size(random.Next(800, 8000), random.Next(600, 8000)) : Pick(random, sizes);
            if (random.Next(4) == 0) size = new Size(size.Height, size.Width);
            return new OverlayDisplay($"DISPLAY-{index}", new Rectangle(new Point(random.Next(-9000, 9000), random.Next(-9000, 9000)), size),
                Dpi(random, size), index == primary);
        }).ToArray();
    }

    // Windows does not offer scales that leave less than about 480 logical pixels.
    private static int Dpi(Random random, Size size)
    {
        var highest = Math.Clamp(Math.Min(size.Width, size.Height) * 96 / 480, MinDpi, MaxDpi);
        return random.Next(2) == 0
            ? random.Next(MinDpi, highest + 1)
            : Pick(random, new[] { 96, 120, 144, 168, 192, 216, 240, 288 }.Where(dpi => dpi <= highest).ToArray());
    }

    private static double Offset(Random random) => random.Next(8) switch
    {
        0 => 0,
        1 => Pick(random, new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.MinValue, double.Epsilon }),
        2 => -random.NextDouble() * 5000,
        _ => random.NextDouble() * 9000,
    };

    private static int Coordinate(Random random) => random.Next(6) switch
    {
        0 => Pick(random, new[] { int.MinValue, int.MaxValue, -32000, 0 }),
        1 => random.Next(int.MinValue, int.MaxValue),
        _ => random.Next(-20000, 20000),
    };

    private static T Pick<T>(Random random, IReadOnlyList<T> values) => values[random.Next(values.Count)];
}

// The registry entry, the files on disk and saved settings, without Windows.
internal sealed class StartupWorld
{
    private string _exe = @"C:\Apps 0\BeijingTimeOverlay.exe";

    public StartupWorld(bool upgraded)
    {
        Files.Add(_exe);
        // Versions up to 1.3.0 could have startup on without StartupConfigured.
        if (upgraded) Command = $"\"{_exe}\"";
    }

    public HashSet<string> Files { get; } = new();
    public string? Command { get; private set; }
    public string? CommandPath => Command?.Trim('"');
    public OverlaySettings Settings { get; private set; } = new();
    public bool SettingsLost { get; private set; }
    public bool Launched { get; private set; }
    public bool UserTurnedOff { get; private set; }
    public bool RegistryWritable { get; set; } = true;
    public string Log { get; private set; } = "start";

    public void Launch()
    {
        StartupManager.EnsureRegistered(Settings, () => Command, Write, Files.Contains);
        Launched = true;
        Log += $", launch{(RegistryWritable ? "" : " (read-only registry)")} -> {Command ?? "off"}";
    }

    public bool Toggle()
    {
        var written = StartupManager.Toggle(Settings, () => Command, Write);
        if (written) UserTurnedOff = Command is null;
        Log += $", toggle -> {Command ?? "off"}";
        return written;
    }

    public void MoveExe(int folder)
    {
        Files.Remove(_exe);
        _exe = $@"C:\Apps {folder}\BeijingTimeOverlay.exe";
        Files.Add(_exe);
        Log += $", move to {_exe}";
    }

    public void LoseSettings(string unreadablePath)
    {
        Settings = SettingsStore.Load(unreadablePath);
        SettingsLost = true;
        Log += ", settings unreadable";
    }

    public void RemoveEntry()
    {
        // Another program or the registry editor; also a way of turning it off.
        if (Command is not null && Settings.StartupConfigured) UserTurnedOff = true;
        Command = null;
        Log += ", entry removed";
    }

    private bool Write(bool enabled)
    {
        if (!RegistryWritable) return false;
        Command = enabled ? $"\"{_exe}\"" : null;
        return true;
    }
}
