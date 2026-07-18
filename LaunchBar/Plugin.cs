using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace LaunchBar;

public sealed class Plugin: IDalamudPlugin {
	[PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
	[PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
	[PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
	[PluginService] internal static IClientState ClientState { get; private set; } = null!;
	[PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
	[PluginService] internal static IDataManager DataManager { get; private set; } = null!;
	[PluginService] internal static IPluginLog Log { get; private set; } = null!;

	private readonly WindowSystem windows = new("LaunchBar");
	private readonly MainWindow main;

	internal readonly Configuration config;
	internal readonly Executor executor = new();

	internal Launchpad? lp = null;
	internal bool shifted = false;

	private readonly ConcurrentDictionary<byte, byte> held = [];
	private readonly ConcurrentQueue<Configuration.Mapping> instant_queued = [];
	private (bool permit_shift, Action<bool> render, Func<bool, Launchpad.Key, byte, bool> pressed)? intercept = null;
	private bool queued_redraw = true;

	public Plugin() {
		this.config = Plugin.PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

		this.main = new(this);
		this.windows.AddWindow(this.main);

		Plugin.PluginInterface.UiBuilder.Draw += this.draw;
		Plugin.PluginInterface.UiBuilder.OpenMainUi += this.main.Toggle;
	}

	internal void createLaunchpad(int input, int output) {
		if (input == -1 || output == -1) return;

		try {
			this.lp?.Dispose();
			this.lp = new Launchpad(input, output);
			this.lp.transform = (Launchpad.Transform)this.config.transform;
			this.lp.on_change += this.change;
		}
		catch (Exception e) {
			Plugin.Log.Error($"failed to create launchpad {e}");
		}
	}

	internal void intercept_press(bool permit_shift, Action<bool> render, Func<bool, Launchpad.Key, byte, bool> pressed) {
		this.intercept = (permit_shift, render, pressed);
		this.queued_redraw = true;
	}

	internal void update() {
		if (this.lp == null) return;

		if (this.intercept.HasValue) {
			this.intercept.Value.render.Invoke(this.shifted);
			if (this.intercept.Value.permit_shift) this.lp.set(new(this.config.shift), this.shifted ? (byte)3 : this.config.paletteShift);
			return;
		}

		this.lp.set(new(this.config.shift), this.shifted ? (byte)3 : this.config.paletteShift);

		while (this.instant_queued.TryDequeue(out var mapping)) this.executor.execute(mapping);

		foreach (var entry in this.shifted ? this.config.shifted : this.config.normal) {
			var status = this.executor.status(entry.Value);
			var modifier = this.executor.modifier(entry.Value);
			var held = this.held.ContainsKey(entry.Key);
			if (status >= Executor.Status.HotbarOutOfRange && status < Executor.Status.Macro && this.executor.retriggerable(entry.Value) && held) this.executor.execute(entry.Value);
			var color = status switch {
				Executor.Status.Empty => this.config.paletteHotbarEmpty,
				Executor.Status.HotbarUnusable => this.config.paletteHotbarUnusable,
				Executor.Status.HotbarCooldown => this.config.paletteHotbarCooldown,
				Executor.Status.HotbarOutOfRange => this.config.paletteHotbarOutOfRange,
				Executor.Status.HotbarCastable => this.config.paletteHotbarCastable,
				Executor.Status.Macro => this.config.paletteMacro,
				Executor.Status.Command => this.config.paletteCommand,
				_ => (byte)127,
			};
			if (this.config.flashCombo && modifier == Executor.Modifier.Combo && DateTime.Now.Millisecond % 500 >= 250) color = this.config.paletteCombo;
			if (held) color = 3;
			this.lp.set(
				new(entry.Key),
				color,
				Launchpad.Animation.Solid
			// modifier switch {
			// 	Executor.Modifier.None => Launchpad.Animation.Solid,
			// 	Executor.Modifier.Combo => this.config.flashCombo ? Launchpad.Animation.Pulsing : Launchpad.Animation.Solid,
			// 	_ => Launchpad.Animation.Solid,
			// }
			);
		}
	}

	private void change(Launchpad.Key key, byte color) {
		if (this.intercept.HasValue) {
			if (this.intercept.Value.permit_shift && key.raw == this.config.shift) {
				if (this.shifted != (color > 0)) {
					this.shifted = color > 0;
					this.queued_redraw = true;
				}
			} else if (this.intercept.Value.pressed.Invoke(this.shifted, key, color)) {
				this.intercept = null;
				this.queued_redraw = true;
			}
			return;
		}

		if (key.raw == this.config.shift) {
			if (this.shifted != (color > 0)) {
				this.shifted = color > 0;
				this.queued_redraw = true;
			}
			return;
		}

		var layer = this.shifted ? this.config.shifted : this.config.normal;

		if (layer.TryGetValue(key.raw, out var mapping)) {
			if (color > 0) {
				if (this.held.TryAdd(key.raw, 0) && !this.executor.retriggerable(mapping)) this.instant_queued.Enqueue(mapping);
			} else this.held.Remove(key.raw, out _);
		}
	}

	private void draw() {
		this.windows.Draw();
		if (this.queued_redraw) {
			this.queued_redraw = false;
			this.lp?.clear();
			this.update();
		} else if (!this.intercept.HasValue) this.update();
	}

	public void Dispose() {
		Plugin.PluginInterface.UiBuilder.Draw -= this.windows.Draw;
		Plugin.PluginInterface.UiBuilder.OpenConfigUi -= this.main.Toggle;
		this.windows.RemoveAllWindows();
		this.lp?.Dispose();
	}
}
