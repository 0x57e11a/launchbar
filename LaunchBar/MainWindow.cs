using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using NAudio.Midi;

namespace LaunchBar;

public sealed partial class MainWindow: Window {
	[GeneratedRegex("(%d+)", RegexOptions.IgnoreCase, "en-US")]
	private static partial Regex number_regex();

	private readonly Plugin plugin;

	private readonly List<string> inputs = [];
	private int selected_input = -1;
	private readonly List<string> outputs = [];
	private int selected_output = -1;

	private byte lastColor = 0;

	private Launchpad.Key pos = new(0, 0);
	private bool shifted = false;
	private bool enabled = false;
	private int section = 0;
	private int slot = 0;
	private readonly byte[] command = new byte[256];

	public MainWindow(Plugin plugin) : base("launchbar") {
		this.plugin = plugin;

		this.refresh();

		if (plugin.config.inputName != null) this.selected_input = this.inputs.IndexOf(plugin.config.inputName);
		if (plugin.config.outputName != null) this.selected_output = this.outputs.IndexOf(plugin.config.outputName);

		if (plugin.config.autoconnect) this.plugin.createLaunchpad(this.selected_input, this.selected_output);
	}

	public override void Draw() {
		if (ImGui.Button("refresh devices")) this.refresh();

		if (ImGui.ListBox("inputs", ref this.selected_input, this.inputs)) {
			this.plugin.config.inputName = this.selected_input != -1 ? this.inputs[this.selected_input] : null;
			this.plugin.config.Save();
		}

		if (ImGui.ListBox("outputs", ref this.selected_output, this.outputs)) {
			this.plugin.config.outputName = this.selected_output != -1 ? this.outputs[this.selected_output] : null;
			this.plugin.config.Save();
		}

		if (ImGui.Checkbox("connect on startup", ref this.plugin.config.autoconnect)) {
			this.plugin.config.Save();
		}

		if (this.plugin.lp == null) {
			ImGui.Text($"disconnected");

			if (ImGui.Button("connect")) {
				Plugin.Log.Info("attempting to connect...");

				try {
					this.plugin.createLaunchpad(this.selected_input, this.selected_output);
				}
				catch (Exception e) {
					Plugin.Log.Error($"failed to connect: {e}");
				}
			}

			return;
		}

		ImGui.Text($"connected to:\n- input: {this.plugin.lp.inputName}\n- output: {this.plugin.lp.outputName}");

		if (ImGui.Button("disconnect")) {
			this.plugin.lp.Dispose();
			this.plugin.lp = null;
		}

		if (ImGui.Combo("transform", ref this.plugin.config.transform, [
			"none",
			"rotate 90 degrees",
			"hotbar 180 degrees",
			"hotbar 270 degrees",
		])) {
			this.plugin.lp!.transform = (Launchpad.Transform)this.plugin.config.transform;
			this.plugin.config.Save();
		}

		ImGui.Separator();

		if (ImGui.CollapsingHeader("display options")) {
			ImGui.Indent(16);

			if (ImGui.Button("pick color")) {
				this.plugin.intercept_press(
					true,
					shifted => {
						var offset = shifted ? 64 : 0;
						for (byte i = 0; i < 64; i++)
							this.plugin.lp!.set(
								new(1 + (i % 8), 1 + (i / 8)),
								(byte)(i + (shifted ? 64 : 0))
							);
					},
					(shifted, c, _) => {
						this.lastColor = (byte)(c.x - 1 + ((c.y - 1) * 8) + (shifted ? 64 : 0));
						return true;
					}
				);
			}

			ImGui.Text($"last picked color: {this.lastColor}");

			ImGui.Separator();

			if (
				ImGui.InputByte("shift key color", ref this.plugin.config.paletteShift)
				| ImGui.InputByte("hotbar empty color", ref this.plugin.config.paletteHotbarEmpty)
				| ImGui.InputByte("hotbar unusable color", ref this.plugin.config.paletteHotbarUnusable)
				| ImGui.InputByte("hotbar cooldown color", ref this.plugin.config.paletteHotbarCooldown)
				| ImGui.InputByte("hotbar out of range color", ref this.plugin.config.paletteHotbarOutOfRange)
				| ImGui.InputByte("hotbar castable color", ref this.plugin.config.paletteHotbarCastable)
				| ImGui.InputByte("macro color", ref this.plugin.config.paletteMacro)
				| ImGui.InputByte("command color", ref this.plugin.config.paletteCommand)
				| ImGui.Checkbox("flash when hotbar slot is highlighted (ants around icon)", ref this.plugin.config.flashCombo)
				| ImGui.InputByte("flash color", ref this.plugin.config.paletteCombo)
			) this.plugin.config.Save();

			ImGui.Indent(-16);
		}

		ImGui.Separator();

		ImGui.Text("normal layer: active while not holding shift key");
		ImGui.Text("shifted layer: active while holding shift key");

		if (ImGui.Button($"set shift key (currently {new Launchpad.Key(this.plugin.config.shift)})")) {
			this.plugin.intercept_press(
				false,
				_ => this.plugin.lp!.clear(this.plugin.config.paletteShift),
				(_, c, _) => {
					this.plugin.config.shift = c.raw;
					this.plugin.config.Save();
					return true;
				}
			);
		}

		ImGui.Separator();

		if (ImGui.Button($"choose key to edit (currently {this.pos.x},{this.pos.y})")) {
			this.plugin.intercept_press(
				true,
				_ => this.plugin.lp!.clear(this.plugin.config.paletteHotbarCastable),
				(shifted, c, _) => {
					this.shifted = shifted;
					this.pos = c;
					this.read_key();
					return true;
				}
			);
		}

		if (this.pos.raw == this.plugin.config.shift) {
			ImGui.Text("cannot edit the key that is used for shifting");
			return;
		}

		if (ImGui.Checkbox("on shift layer?", ref this.shifted)) this.read_key();

		if (ImGui.Button("chain next")) {
			this.plugin.intercept_press(
				true,
				_ => this.plugin.lp!.clear(this.plugin.config.paletteHotbarCastable),
				(shifted, c, _) => {
					this.shifted = shifted;
					this.pos = c;
					if (this.section == (int)Configuration.Section.Command) {
						var command = Encoding.UTF8.GetString(this.command);
						MainWindow.number_regex().Replace(command, m => (Convert.ToInt32(m.Groups[1].Value) + 1).ToString());
					} else this.slot = slot + 1;
					this.write_key();
					return true;
				}
			);
		}

		ImGui.Separator();

		if (ImGui.Checkbox("key enabled", ref this.enabled)) this.write_key();

		if (this.enabled) {
			ImGui.Indent(16);

			if (ImGui.Combo("action section", ref this.section, [
				"hotbar 1",
				"hotbar 2",
				"hotbar 3",
				"hotbar 4",
				"hotbar 5",
				"hotbar 6",
				"hotbar 7",
				"hotbar 8",
				"hotbar 9",
				"hotbar 10",
				"pet hotbar",
				"individual macro",
				"shared macro",
				"command",
			])) this.write_key();
			if (this.section == (int)Configuration.Section.Command) {
				if (ImGui.InputText("command", this.command)) this.write_key();
			} else {
				if (ImGui.InputInt("action/macro slot", ref this.slot)) this.write_key();
			}

			if (ImGui.Button("execute now")) {
				var layer = this.shifted ? this.plugin.config.shifted : this.plugin.config.normal;
				if (layer.TryGetValue(this.pos.raw, out var mapping)) {
					this.plugin.executor.execute(mapping);
				}
			}

			ImGui.Indent(-16);
		}
	}

	private void read_key() {
		if (this.pos.raw == this.plugin.config.shift) return;

		var layer = this.shifted ? this.plugin.config.shifted : this.plugin.config.normal;
		if (layer.TryGetValue(this.pos.raw, out var mapping)) {
			this.enabled = true;
			this.section = (int)mapping.section;
			this.slot = mapping.slot + 1;
			Array.Clear(this.command);
			Encoding.Default.GetBytes(mapping.command ?? "").CopyTo(this.command, 0);
		} else {
			this.enabled = false;
			this.section = (int)Configuration.Section.Hotbar1;
			this.slot = 1;
			Array.Clear(this.command);
		}
	}

	private void write_key() {
		if (this.pos.raw == this.plugin.config.shift) return;

		if (this.section == (int)Configuration.Section.Command) this.slot = 1;
		else Array.Clear(this.command);

		var layer = this.shifted ? this.plugin.config.shifted : this.plugin.config.normal;
		if (this.enabled) layer[this.pos.raw] = new Configuration.Mapping((Configuration.Section)this.section, this.slot - 1, Encoding.Default.GetString(this.command));
		else layer.Remove(this.pos.raw);

		this.plugin.config.Save();

		this.plugin.lp!.clear();
		this.plugin.update();
	}

	private void refresh() {
		this.inputs.Clear();
		var numInputs = MidiIn.NumberOfDevices;
		for (var i = 0; i < numInputs; i++) this.inputs.Add(MidiIn.DeviceInfo(i).ProductName);

		this.outputs.Clear();
		var numOutputs = MidiOut.NumberOfDevices;
		for (var i = 0; i < numOutputs; i++) this.outputs.Add(MidiOut.DeviceInfo(i).ProductName);
	}
}
