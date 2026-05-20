using Dalamud.Configuration;
using System;
using System.Collections.Generic;

namespace SamplePlugin;

[Serializable]
public class Configuration : IPluginConfiguration {
	[Serializable]
	public enum Section : int {
		Hotbar1 = 0,
		Hotbar2 = 1,
		Hotbar3 = 2,
		Hotbar4 = 3,
		Hotbar5 = 4,
		Hotbar6 = 5,
		Hotbar7 = 6,
		Hotbar8 = 7,
		Hotbar9 = 8,
		Hotbar10 = 9,
		PetHotbar = 10,
		IndividualMacro = 11,
		SharedMacro = 12,
		Command = 13,
	}

	[Serializable]
	public readonly struct Mapping(Section section, int slot, string command) {
		public readonly Section section = section;
		public readonly int slot = slot;
		public readonly string command = command;
		// public readonly bool retrigger = retrigger;
	}

	public int Version { get; set; } = 1;

	public bool autoconnect = false;
	public string? inputName = null;
	public string? outputName = null;

	public byte paletteShift = 45; // blue
	public byte paletteHotbarEmpty = 1; // grey
	public byte paletteHotbarUnusable = 121; // dark red
	public byte paletteHotbarCooldown = 121; // red
	public byte paletteHotbarOutOfRange = 124; // yellow
	public byte paletteHotbarCastable = 81; // lavender
	public byte paletteMacro = 96; // orange
	public byte paletteCommand = 32; // mint

	public bool flashCombo = true;
	public byte paletteCombo = 33; // teal

	public int shift = new Launchpad.Key(0, 1).index; // shift

	public readonly Dictionary<int, Mapping> normal = [];
	public readonly Dictionary<int, Mapping> shifted = [];

	// The below exists just to make saving less cumbersome
	public void Save() {
		Plugin.PluginInterface.SavePluginConfig(this);
	}
}
