using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using NAudio.Midi;

namespace LaunchBar;

public sealed class Launchpad: IDisposable {
	[TypeConverter(typeof(KeyTypeConverter))]
	public readonly struct Key(byte index) {
		private sealed class KeyTypeConverter: TypeConverter {
			public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) {
				Plugin.Log.Debug($"convert key from {context}, {sourceType}");
				return base.CanConvertFrom(context, sourceType);
			}
		}

		public readonly byte raw = index;

		public readonly int x { get => (byte)(this.raw % 10); }
		public readonly int y { get => (byte)(9 - (this.raw / 10)); }

		public Key(int x, int y) : this((byte)(x + ((9 - y) * 10))) { }

		public readonly Key transform_forward(Transform tf) => tf switch {
			Transform.None => this,
			Transform.Rotate90 => new(this.y, 9 - this.x),
			Transform.Rotate180 => new(9 - this.x, 9 - this.y),
			Transform.Rotate270 => new(9 - this.y, this.x),
			_ => this,
		};

		public readonly Key transform_reverse(Transform tf) => this.transform_forward(tf switch {
			Transform.Rotate90 => Transform.Rotate270,
			Transform.Rotate270 => Transform.Rotate90,
			_ => tf,
		});

		public static bool operator ==(Key lhs, Key rhs) => lhs.raw == rhs.raw;
		public static bool operator !=(Key lhs, Key rhs) => lhs.raw != rhs.raw;

		public override readonly string ToString() => $"{this.x},{this.y}";
		public override bool Equals([NotNullWhen(true)] object? obj) => base.Equals(obj);
		public override int GetHashCode() => base.GetHashCode();
	}

	public enum Transform: int {
		None = 0,
		Rotate90 = 1,
		Rotate180 = 2,
		Rotate270 = 3,
	}

	public enum Animation {
		Solid,
		Pulsing,
		Flashing,
	}

	private enum SysEx: byte {
		SetAllLEDs = 0x0e,
		//PulseLED = 0x28,
		PulseLED = 0x0a,
		FlashLED = 0x23,
	}

	public readonly string inputName;
	public readonly MidiIn input;
	public readonly string outputName;
	public readonly MidiOut output;
	public Transform transform = Transform.None;

	public event Action<Key, byte>? on_change;

	public Launchpad(int input, int output) {
		this.inputName = MidiIn.DeviceInfo(input).ProductName;
		this.outputName = MidiOut.DeviceInfo(output).ProductName;

		try {
			this.input = new(input);
			this.input.Start();
			this.input.MessageReceived += this.rx;
			this.input.ErrorReceived += (_, err) => Plugin.Log.Error($"midi error: {err}");
			this.output = new(output);

			this.clear();
		}
		catch {
			this.Dispose();
			throw;
		}

		Plugin.Log.Info("successfully connected");
	}

	public void clear(byte color = 0, Animation anim = Animation.Solid) {
		// this.SysEx(SysExCommand.SetAllLEDs, [0x00]); // supposedly clears but just sets everything to white. thanks, novation!
		for (var y = 0; y < 10; y++)
			for (var x = 0; x < 10; x++)
				this.set(new(x, y), color, anim);
	}

	private static readonly byte[] set_sysex_buf = [0x00, 0x00];
	public void set(Key key, byte color, Animation anim = Animation.Solid) {
		if (anim == Animation.Solid) this.tx((key.x > 0 && key.x < 9 && key.y > 0 && key.y < 9) ? MidiCommandCode.NoteOn : MidiCommandCode.ControlChange, key.transform_forward(this.transform).raw, color);
		else {
			Launchpad.set_sysex_buf[0] = key.transform_forward(this.transform).raw;
			Launchpad.set_sysex_buf[1] = color;
			this.sysex(anim == Animation.Pulsing ? SysEx.PulseLED : SysEx.FlashLED, Launchpad.set_sysex_buf);
		}
	}

	private void tx(MidiCommandCode command, byte first, byte second, byte channel = 1) => this.output.Send((channel - 1 + (int)command) | (first << 8) | (second << 16));

	private static readonly byte[] sysex_header_buf = [0xf0, 0x00, 0x20, 0x29, 0x02, 0x10, (byte)SysEx.SetAllLEDs];
	private static readonly byte[] sysex_footer_buf = [0xf7];
	private void sysex(SysEx command, byte[] bytes) {
		Launchpad.sysex_header_buf[6] = (byte)command;
		this.output.SendBuffer(Launchpad.sysex_header_buf);
		this.output.SendBuffer(bytes);
		this.output.SendBuffer(Launchpad.sysex_footer_buf);
	}

	private void rx(object? sender, MidiInMessageEventArgs evt) {
		try {
			switch (evt.MidiEvent) {
				case NoteEvent data:
					this.on_change?.Invoke(new Key((byte)data.NoteNumber).transform_reverse(this.transform), (byte)data.Velocity);
					break;
				case ControlChangeEvent data:
					this.on_change?.Invoke(new Key((byte)data.Controller).transform_reverse(this.transform), (byte)data.ControllerValue);
					break;
			}
		}
		catch (Exception e) {
			Plugin.Log.Error($"error while receiving launchpad event: {e}");
		}
	}

	public void Dispose() {
		Plugin.Log.Info("disconnecting");

		this.input?.Stop();
		this.input?.Dispose();
		this.output?.Dispose();
		GC.SuppressFinalize(this);
	}

	~Launchpad() => this.Dispose();
}
