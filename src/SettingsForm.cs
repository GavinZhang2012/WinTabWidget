using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace WinTabWidget
{
    // The window where you choose what Win+Tab does. Dark, to match the widget.
    internal sealed class SettingsForm : Form
    {
        private static readonly Color[] Presets =
        {
            Color.FromArgb(124, 92, 255), // purple (the default)
            Color.FromArgb(0, 120, 212),  // Windows blue
            Color.FromArgb(0, 153, 188),  // teal
            Color.FromArgb(16, 163, 94),  // green
            Color.FromArgb(247, 99, 12),  // orange
            Color.FromArgb(227, 0, 140),  // pink
            Color.FromArgb(232, 17, 35),  // red
        };

        private readonly Settings settings;
        private readonly float scale;
        private readonly Font baseFont = new Font("Segoe UI", 9.5f);
        private readonly Font smallFont = new Font("Segoe UI", 8.5f);
        private readonly Font sectionFont = new Font("Segoe UI Semibold", 9f);

        private readonly DarkDropDown action;
        private RoundButton browse, appsButton, save, cancel, tryIt, shortcuts;

        // Pinned apps: edited here as a copy, saved with the rest.
        private readonly List<PinnedApp> pins = new List<PinnedApp>();
        private readonly TextBox addBox = new TextBox();
        private readonly RoundPanel addPanel = new RoundPanel();
        private readonly Label pinNote = new Label();
        private PinBar pinBar;
        private Panel bottomLine;
        private readonly ContextMenuStrip pinMenu = new ContextMenuStrip();
        private readonly FlowLayoutPanel swatchRow = new FlowLayoutPanel();
        private readonly List<Swatch> swatches = new List<Swatch>();
        private readonly FlatSlider opacity = new FlatSlider();
        private readonly Label opacityValue = new Label();
        private readonly ToggleSwitch showClock, holdToSwitch, allDesktops, fullScreen, startup;
        private readonly List<ToggleSwitch> toggles = new List<ToggleSwitch>();
        private readonly Dictionary<ToggleSwitch, Label> toggleLabels = new Dictionary<ToggleSwitch, Label>();
        private Color chosenAccent;

        // Two columns: Shortcut + Look on the left, Behaviour on the right.
        private int y;              // where the next row goes
        private int left, width;    // the column being filled

        public event EventHandler TryItRequested;

        private int S(int px) { return (int)Math.Round(px * scale); }

        public SettingsForm(Settings settings)
        {
            this.settings = settings;
            chosenAccent = settings.Accent;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;

            Text = "WinTab Widget settings";
            Font = baseFont;
            BackColor = Ui.Bg;
            ForeColor = Ui.TextMain;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Ui.SmallLogo;
            KeyPreview = true;

            int margin = S(24), columnGap = S(40);
            left = margin;
            width = S(400);
            y = S(16);
            action = new DarkDropDown(baseFont, scale);

            // ---- Shortcut ----
            Section("SHORTCUT");
            FieldLabel("When I press Win+Tab");
            foreach (var a in Settings.ShownActions) action.Items.Add(Settings.ActionName(a));
            action.SelectedIndex = Math.Max(0, Array.IndexOf(Settings.ShownActions, settings.Action));
            action.SelectedIndexChanged += delegate { UpdateEnabled(); };
            action.SetBounds(left, y, width, action.Height);
            Controls.Add(action);
            y += action.Height + S(10);

            Note("Tip: Win+Shift+Tab always opens Windows Task View.");
            y += S(14);

            // ---- Look ----
            Section("LOOK");
            FieldLabel("Widget colour");
            swatchRow.SetBounds(left - S(3), y, width + S(6), S(36));
            swatchRow.WrapContents = false;
            swatchRow.Padding = Padding.Empty;
            swatchRow.Margin = Padding.Empty;
            foreach (var c in Presets) AddSwatch(c);
            if (!IsPreset(chosenAccent)) AddSwatch(chosenAccent);
            var custom = new RoundButton(Ui.GlyphAdd, "Custom", smallFont, scale) { Fill = Ui.Panel2, HoverFill = Ui.Panel3 };
            custom.Height = S(30);
            custom.Margin = new Padding(S(6), S(3), 0, 0);
            custom.Click += delegate
            {
                using (var dlg = new ColorDialog { Color = chosenAccent, FullOpen = true })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    var picked = Color.FromArgb(dlg.Color.R, dlg.Color.G, dlg.Color.B);
                    if (!IsPreset(picked))
                    {
                        // Only one custom colour at a time: replace the old one.
                        if (swatches.Count > Presets.Length) swatches[swatches.Count - 1].Colour = picked;
                        else { AddSwatch(picked); swatchRow.Controls.SetChildIndex(custom, swatchRow.Controls.Count - 1); }
                    }
                    PickAccent(picked);
                }
            };
            swatchRow.Controls.Add(custom);
            Controls.Add(swatchRow);
            y += swatchRow.Height + S(10);

            // Opacity: name, slider and value on one row
            var opacityLabel = new Label { Text = "Widget opacity", AutoSize = true, ForeColor = Ui.TextMain };
            Controls.Add(opacityLabel);
            int rowH = S(28);
            opacityLabel.Location = new Point(left, y + (rowH - opacityLabel.PreferredHeight) / 2);
            opacityValue.AutoSize = false;
            opacityValue.TextAlign = ContentAlignment.MiddleRight;
            opacityValue.ForeColor = Ui.TextDim;
            opacityValue.Text = settings.OpacityPercent + "%";
            opacityValue.SetBounds(left + width - S(44), y, S(44), rowH);
            Controls.Add(opacityValue);
            opacity.Minimum = 50;
            opacity.Maximum = 100;
            opacity.Value = settings.OpacityPercent;
            opacity.ValueChanged += delegate { opacityValue.Text = opacity.Value + "%"; };
            int sliderX = left + opacityLabel.PreferredWidth + S(14);
            opacity.SetBounds(sliderX, y, opacityValue.Left - S(8) - sliderX, rowH);
            Controls.Add(opacity);
            y += rowH;
            int leftBottom = y;

            // ---- Behaviour (right column) ----
            left = margin + width + columnGap;
            y = S(16);
            Section("BEHAVIOUR");
            showClock = Toggle("Show a clock", null, settings.ShowClock);
            holdToSwitch = Toggle("Hold to switch", "Hold Win, tap Tab, let go of Win to switch", settings.HoldToSwitch);
            allDesktops = Toggle("Windows from every desktop", "Also list windows on your other virtual desktops", settings.AllDesktops);
            fullScreen = Toggle("Full screen", "Cover the whole screen instead of a small box", settings.FullScreen);
            bool startsWithWindows = false;
            try { startsWithWindows = Settings.StartWithWindows; } catch (Exception) { }
            startup = Toggle("Start with Windows", null, startsWithWindows);

            // A faint line between the columns, then the buttons along the bottom at full width.
            y = Math.Max(y, leftBottom);
            Controls.Add(new Panel { BackColor = Ui.Line, Bounds = new Rectangle(margin + width + columnGap / 2, S(20), 1, y - S(20)) });
            left = margin;
            width = width * 2 + columnGap;
            y += S(20);
            Controls.Add(new Panel { BackColor = Ui.Line, Bounds = new Rectangle(left, y, width, 1) });
            y += S(16);

            // ---- Pinned apps (full width) ----
            Section("PINNED APPS");
            foreach (var p in settings.Pins) pins.Add(new PinnedApp { Name = p.Name, Command = p.Command });

            // Add row: type a website/path and press Enter, or pick with Apps / Browse.
            browse = new RoundButton(Ui.GlyphFolder, "Browse", baseFont, scale) { Fill = Ui.Panel2, HoverFill = Ui.Panel3 };
            appsButton = new RoundButton(Ui.GlyphApps, "Apps", baseFont, scale) { Fill = Ui.Panel2, HoverFill = Ui.Panel3 };
            browse.Location = new Point(left + width - browse.Width, y);
            appsButton.Location = new Point(browse.Left - S(8) - appsButton.Width, y);
            browse.Click += delegate
            {
                using (var dlg = new OpenFileDialog { Title = "Pick an app or file to pin", Filter = "Apps|*.exe;*.lnk;*.bat;*.cmd|Anything|*.*" })
                    if (dlg.ShowDialog(this) == DialogResult.OK) AddPin(System.IO.Path.GetFileNameWithoutExtension(dlg.FileName), dlg.FileName);
            };
            appsButton.Click += delegate
            {
                Cursor = Cursors.WaitCursor;
                using (var picker = new AppPicker(chosenAccent))
                {
                    Cursor = Cursors.Default;
                    if (picker.ShowDialog(this) == DialogResult.OK) AddPin(picker.Picked.Name, picker.Picked.Command);
                }
            };
            addPanel.Fill = Ui.Panel2;
            addPanel.BackColor = Ui.Bg;
            addPanel.Radius = S(8);
            addPanel.SetBounds(left, y, appsButton.Left - S(8) - left, browse.Height);
            addBox.BorderStyle = BorderStyle.None;
            addBox.BackColor = Ui.Panel2;
            addBox.ForeColor = Ui.TextMain;
            addBox.SetBounds(S(12), (browse.Height - addBox.PreferredHeight) / 2, addPanel.Width - S(24), addBox.PreferredHeight);
            addBox.HandleCreated += delegate
            {
                // Grey hint text shown while the box is empty.
                NativeMethods.SendMessage(addBox.Handle, 0x1501 /* EM_SETCUEBANNER */, new IntPtr(1), "Type a website or path and press Enter, e.g. google.com");
            };
            addBox.TextChanged += delegate { ShowPinNote(null); };
            addPanel.Controls.Add(addBox);
            Controls.Add(addPanel);
            Controls.Add(appsButton);
            Controls.Add(browse);
            y += browse.Height + S(4);

            pinNote.AutoSize = false;
            pinNote.AutoEllipsis = true;
            pinNote.Font = smallFont;
            pinNote.SetBounds(left, y, width, smallFont.Height + S(4));
            Controls.Add(pinNote);
            y += pinNote.Height + S(8);

            pinBar = new PinBar(baseFont, scale) { BackColor = Ui.Bg, Pins = pins, AddText = "" };
            pinBar.Location = new Point(left, y);
            pinBar.Width = width;
            pinBar.PinClicked += delegate (int i, Point at, MouseButtons b) { ShowPinMenu(i, at); };
            pinBar.PinMoved += delegate (int from, int to)
            {
                var p = pins[from];
                pins.RemoveAt(from);
                pins.Insert(to, p);
                PinsChanged();
            };
            Controls.Add(pinBar);

            bottomLine = new Panel { BackColor = Ui.Line };
            Controls.Add(bottomLine);

            // ---- Buttons ----
            cancel = new RoundButton("", "Cancel", baseFont, scale) { Fill = Ui.Panel2, HoverFill = Ui.Panel3 };
            save = new RoundButton("", "Save", baseFont, scale) { TextColor = Color.White, HoverTextColor = Color.White };
            tryIt = new RoundButton("", "Save & try it", baseFont, scale) { Fill = Ui.Panel2, HoverFill = Ui.Panel3 };
            save.Width = Math.Max(save.Width, S(96));
            cancel.Width = Math.Max(cancel.Width, S(96));
            foreach (var b in new[] { save, cancel, tryIt }) Controls.Add(b);
            // Bottom-left: the list of every shortcut (also F1).
            shortcuts = new RoundButton("" /* keyboard */, "Shortcuts", baseFont, scale) { Fill = Ui.Panel2, HoverFill = Ui.Panel3 };
            shortcuts.Click += delegate { ShowShortcuts(); };
            Controls.Add(shortcuts);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            save.Click += delegate { SaveAndClose(false); };
            tryIt.Click += delegate { SaveAndClose(true); };

            PinsChanged(); // places the pin tiles, the line and the buttons, and sizes the window
            ApplyAccent();
            UpdateEnabled();
        }

        // The pin tiles can take one or more rows, so everything under them moves to fit.
        private void PinsChanged()
        {
            pinBar.Reload(false);
            int tilesHeight = pinBar.PreferredHeightFor(pinBar.Width);
            pinBar.Height = Math.Max(1, tilesHeight);
            int y = pinBar.Top + tilesHeight + S(tilesHeight > 0 ? 20 : 4);
            bottomLine.Bounds = new Rectangle(left, y, width, 1);
            y += S(16);
            int bx = left + width;
            foreach (var b in new[] { save, cancel, tryIt })
            {
                bx -= b.Width;
                b.Location = new Point(bx, y);
                bx -= S(10);
            }
            shortcuts.Location = new Point(left, y);
            y += save.Height + S(20);
            ClientSize = new Size(left * 2 + width, y);
            ShowPinNote(null);
        }

        private void ShowShortcuts()
        {
            using (var sheet = new ShortcutsForm(chosenAccent)) sheet.ShowDialog(this);
        }

        // Called by the tray when a pin was added from the widget while this window is open.
        public void ReloadPins()
        {
            pins.Clear();
            foreach (var p in settings.Pins) pins.Add(new PinnedApp { Name = p.Name, Command = p.Command });
            PinsChanged();
        }

        private bool AddPin(string name, string command)
        {
            if (pins.Count >= Settings.MaxPins) { ShowPinNote("You can pin up to " + Settings.MaxPins + " apps (Alt+1–9). Remove one first."); return false; }
            string problem = Launcher.Check(command);
            if (problem != null) { ShowPinNote(problem); return false; }
            pins.Add(new PinnedApp { Name = name, Command = command.Trim() });
            addBox.Text = "";
            PinsChanged();
            return true;
        }

        // Adds what's typed in the box. A bare "google.com" gets https:// in front.
        private bool AddTyped()
        {
            string c = addBox.Text.Trim();
            if (c.Length == 0) return true;
            if (!c.Contains("://") && !c.Contains(@"\") && !c.Contains(":") && c.Contains(".") && !c.Contains(" ")
                && !c.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                c = "https://" + c;
            return AddPin(Settings.NameFor(c), c);
        }

        private void ShowPinNote(string problem)
        {
            if (problem != null)
            {
                pinNote.Text = problem;
                pinNote.ForeColor = Color.FromArgb(255, 120, 110);
                return;
            }
            pinNote.ForeColor = Ui.TextDim;
            pinNote.Text = pins.Count == 0
                ? "Pinned apps show at the top of the widget. Alt+1–9 opens them."
                : "Shown at the top of the widget, Alt+1–9 opens them. Drag to reorder, click one to move or remove it.";
        }

        private void ShowPinMenu(int i, Point at)
        {
            MenuStyle.Apply(pinMenu, chosenAccent, scale);
            pinMenu.Items.Clear();
            MenuStyle.Heading(pinMenu, pins[i].Name + "   Alt+" + (i + 1), pinBar.IconAt(i));
            MenuStyle.Item(pinMenu, "", "Try it", delegate
            {
                string error = Launcher.Run(pins[i].Command);
                if (error != null) ShowPinNote(error);
            });
            MenuStyle.Line(pinMenu);
            MenuStyle.Item(pinMenu, "", "Move left", delegate { Swap(i, i - 1); }, i > 0);
            MenuStyle.Item(pinMenu, "", "Move right", delegate { Swap(i, i + 1); }, i < pins.Count - 1);
            MenuStyle.Line(pinMenu);
            MenuStyle.Item(pinMenu, "", "Remove", delegate { pins.RemoveAt(i); PinsChanged(); }, true, true);
            // Open it just under the tile, lined up with its left edge, rather than wherever the mouse was.
            pinMenu.Show(pinBar, new Point(pinBar.TileBounds(i).Left, pinBar.TileBounds(i).Bottom + S(4)));
        }

        private void Swap(int a, int b)
        {
            var t = pins[a]; pins[a] = pins[b]; pins[b] = t;
            PinsChanged();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Ui.DarkTitleBar(Handle);
        }

        // Enter saves, Esc cancels (the buttons are custom, so AcceptButton/CancelButton don't apply).
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            if (keyData == Keys.F1) { ShowShortcuts(); return true; }
            if (keyData == Keys.Enter)
            {
                if (addBox.Focused && addBox.Text.Trim().Length > 0) AddTyped(); // Enter in the box adds it
                else SaveAndClose(false);
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        // Saves and closes. Something left typed in the add box gets pinned first; if it can't be
        // (file not found), it says why and stays open.
        private void SaveAndClose(bool tryIt)
        {
            if (!AddTyped()) { addBox.Focus(); return; }
            SaveSettings();
            DialogResult = DialogResult.OK;
            Close();
            if (tryIt && TryItRequested != null) TryItRequested(this, EventArgs.Empty);
        }

        // ---- Layout helpers ----

        private void Section(string text)
        {
            var l = new Label { Text = text, Font = sectionFont, ForeColor = Ui.TextDim, AutoSize = true, Location = new Point(left, y) };
            Controls.Add(l);
            y += l.PreferredHeight + S(8);
        }

        private void FieldLabel(string text) { FieldLabel(new Label { Text = text }); }

        private void FieldLabel(Label l)
        {
            l.AutoSize = true;
            l.ForeColor = Ui.TextMain;
            l.Location = new Point(left, y);
            Controls.Add(l);
            y += l.PreferredHeight + S(6);
        }

        private void Note(string text)
        {
            var l = new Label { Text = text, Font = smallFont, ForeColor = Ui.TextDim, AutoSize = true, Location = new Point(left, y) };
            Controls.Add(l);
            y += l.PreferredHeight;
        }

        // A row with the setting's name (and an optional explanation) on the left and a switch on the right.
        private ToggleSwitch Toggle(string text, string description, bool on)
        {
            if (toggles.Count > 0)
            {
                var line = new Panel { BackColor = Ui.Line, Bounds = new Rectangle(left, y, width, 1) };
                Controls.Add(line);
            }
            int top = y + S(8);
            var textRoom = new Size(width - S(60), 0); // long text wraps instead of running under the switch
            var name = new Label { Text = text, AutoSize = true, MaximumSize = textRoom, ForeColor = Ui.TextMain, Location = new Point(left, top) };
            Controls.Add(name);
            int bottom = top + name.Height;
            if (description != null)
            {
                var desc = new Label { Text = description, Font = smallFont, AutoSize = true, MaximumSize = textRoom, ForeColor = Ui.TextDim, Location = new Point(left, bottom) };
                Controls.Add(desc);
                bottom += desc.Height;
            }
            bottom += S(8);

            var t = new ToggleSwitch(scale) { Checked = on };
            t.Location = new Point(left + width - t.Width, y + (bottom - y - t.Height) / 2);
            Controls.Add(t);
            name.Cursor = Cursors.Hand;
            name.Click += delegate { if (t.Enabled) t.Checked = !t.Checked; };
            toggles.Add(t);
            toggleLabels[t] = name;
            y = bottom;
            return t;
        }

        private void AddSwatch(Color c)
        {
            var s = new Swatch(c, S(32)) { Margin = new Padding(0, 0, S(4), 0) };
            s.Click += delegate { PickAccent(s.Colour); };
            swatches.Add(s);
            swatchRow.Controls.Add(s);
        }

        private static bool IsPreset(Color c)
        {
            foreach (var p in Presets) if (p.ToArgb() == c.ToArgb()) return true;
            return false;
        }

        private void PickAccent(Color c)
        {
            chosenAccent = c;
            ApplyAccent();
        }

        // Shows the chosen colour everywhere in this window straight away.
        private void ApplyAccent()
        {
            foreach (var s in swatches) { s.Selected = s.Colour.ToArgb() == chosenAccent.ToArgb(); s.Invalidate(); }
            foreach (var t in toggles) { t.Accent = chosenAccent; t.Invalidate(); }
            opacity.Accent = chosenAccent;
            opacity.Invalidate();
            save.Fill = chosenAccent;
            save.HoverFill = Ui.Mix(chosenAccent, Color.White, 0.15f);
            save.PressFill = Ui.Mix(chosenAccent, Color.Black, 0.2f);
            save.Invalidate();
            action.Accent = chosenAccent;
            action.Invalidate();
        }

        private void UpdateEnabled()
        {
            bool widget = Settings.ShownActions[action.SelectedIndex] == WinTabAction.Widget;
            foreach (var t in new[] { holdToSwitch, showClock, allDesktops, fullScreen })
            {
                t.Enabled = widget;
                toggleLabels[t].ForeColor = widget ? Ui.TextMain : Ui.TextDim;
            }
            opacity.Enabled = widget;
        }

        private void SaveSettings()
        {
            settings.Action = Settings.ShownActions[action.SelectedIndex];
            settings.Pins.Clear();
            settings.Pins.AddRange(pins); // same list object, so the widget sees the change
            settings.Accent = chosenAccent;
            settings.OpacityPercent = opacity.Value;
            settings.ShowClock = showClock.Checked;
            settings.HoldToSwitch = holdToSwitch.Checked;
            settings.AllDesktops = allDesktops.Checked;
            settings.FullScreen = fullScreen.Checked;
            settings.Save();
            try { Settings.StartWithWindows = startup.Checked; }
            catch (Exception ex) { MessageBox.Show(this, "Couldn't change the startup setting: " + ex.Message, Text); }
        }
    }
}
