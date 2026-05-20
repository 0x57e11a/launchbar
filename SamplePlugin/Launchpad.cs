using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using NAudio.Midi;

namespace SamplePlugin;

public sealed class Launchpad: IDisposable {
	[TypeConverter(typeof(KeyTypeConverter))]
	public readonly struct Key(int index) {
		private sealed class KeyTypeConverter: TypeConverter {
            public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) {
				Plugin.Log.Debug($"convert key from {context}, {sourceType}");
                return base.CanConvertFrom(context, sourceType);
            }
		}

		public readonly int index = index;

		public readonly int x { get => (byte)(this.index % 10); }
		public readonly int y { get => (byte)(9 - (this.index / 10)); }

		public Key(int x, int y): this(x + ((9 - y) * 10)) {}

		public static bool operator ==(Key lhs, Key rhs) => lhs.index == rhs.index;
		public static bool operator !=(Key lhs, Key rhs) => lhs.index != rhs.index;

		public override readonly string ToString() => $"{this.x},{this.y}";
		public override bool Equals([NotNullWhen(true)] object? obj) => base.Equals(obj);
        public override int GetHashCode() => base.GetHashCode();
	}

	public enum Animation {
		Solid,
		Pulsing,
		Flashing,
	}

	private enum SysExCommand: byte {
		SetAllLEDs = 0x0e,
		//PulseLED = 0x28,
		PulseLED = 0x0a,
		FlashLED = 0x23,
	}

	public readonly string inputName;
	public readonly MidiIn input;
	public readonly string outputName;
	public readonly MidiOut output;

	public event Action<Key, byte>? OnChange;

	public Launchpad(int input, int output) {
		this.inputName = MidiIn.DeviceInfo(input).ProductName;
		this.outputName = MidiOut.DeviceInfo(output).ProductName;

		try {
			this.input = new(input);
			this.input.Start();
			this.input.MessageReceived += this.Receive;
			this.input.ErrorReceived += (_, err) => Plugin.Log.Error($"midi error: {err}");
			this.output = new(output);

			this.Clear();
		} catch {
			this.Dispose();
			throw;
		}

		Plugin.Log.Info("successfully connected");
	}

	public void Clear(byte color = 0, Animation anim = Animation.Solid) {
		// this.SysEx(SysExCommand.SetAllLEDs, [0x00]); // supposedly clears but just sets everything to white. thanks, novation!
		for (var y = 0; y < 10; y++)
			for (var x = 0; x < 10; x++)
				this.Set(new(x, y), color, anim);
	}

	public void Set(Key key, byte color, Animation anim = Animation.Solid) {
		if (anim == Animation.Solid) this.Send((key.x > 0 && key.x < 9 && key.y > 0 && key.y < 9) ? MidiCommandCode.NoteOn : MidiCommandCode.ControlChange, (byte)key.index, color);
		else this.SysEx(anim == Animation.Pulsing ? SysExCommand.PulseLED : SysExCommand.FlashLED, [(byte)key.index, color]);
	}

	private void Send(MidiCommandCode command, byte first, byte second, byte channel = 1) => this.output.Send((channel - 1 + (int)command) | (first << 8) | (second << 16));

	private void SysEx(SysExCommand command, byte[] bytes) {
		this.output.SendBuffer([0xf0, 0x00, 0x20, 0x29, 0x02, 0x10, (byte)command]);
		this.output.SendBuffer(bytes);
		this.output.SendBuffer([0xf7]);
	}

	private void Receive(object? sender, MidiInMessageEventArgs evt) {
		try {
			switch (evt.MidiEvent) {
				case NoteEvent data:
					this.OnChange?.Invoke(new((byte)data.NoteNumber), (byte)data.Velocity);
					break;
				case ControlChangeEvent data:
					this.OnChange?.Invoke(new((byte)data.Controller), (byte)data.ControllerValue);
					break;
			}
		} catch (Exception e) {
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
	
	~Launchpad() {
		this.Dispose();
	}
}
