using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using FFXIVClientStructs.Interop;

namespace SamplePlugin;

public sealed unsafe class Executor {
	public enum Status {
		Empty,
		HotbarUnusable,
		HotbarCooldown,
		HotbarOutOfRange,
		HotbarCastable,
		Macro,
		Command,
	}

	public enum Modifier {
		None,
		Combo,
	}

	private readonly ActionManager* action = ActionManager.Instance();
	private readonly RaptureHotbarModule* hotbar = RaptureHotbarModule.Instance();
	private readonly RaptureMacroModule* macro = RaptureMacroModule.Instance();
	private readonly RaptureShellModule* shell = RaptureShellModule.Instance();

	public HashSet<Configuration.Mapping> queued = [];

	public void execute(Configuration.Mapping mapping) {
		if (mapping.section == Configuration.Section.IndividualMacro) this.individualMacro(mapping.slot);
		else if (mapping.section == Configuration.Section.SharedMacro) this.sharedMacro(mapping.slot);
		else if (mapping.section == Configuration.Section.Command) this.command(mapping.command);
		else this.cast(mapping.section, mapping.slot);
	}
	
	public Status status(Configuration.Mapping mapping) {
		if (mapping.slot < 0) return Status.Empty;

		if (mapping.section == Configuration.Section.IndividualMacro) return mapping.slot < this.macro->Individual.Length && this.macro->Individual.GetPointer(mapping.slot) != null ? Status.Macro : Status.Empty;
		if (mapping.section == Configuration.Section.SharedMacro) return mapping.slot < this.macro->Shared.Length && this.macro->Shared.GetPointer(mapping.slot) != null ? Status.Macro : Status.Empty;
		if (mapping.section == Configuration.Section.Command) return Status.Command;

		if (mapping.section < Configuration.Section.Hotbar1 || mapping.section > Configuration.Section.PetHotbar || mapping.slot > 11) return Status.Empty;

		var slot = (mapping.section == Configuration.Section.PetHotbar ? this.hotbar->PetHotbar : this.hotbar->Hotbars[(int)mapping.section]).GetHotbarSlot((uint)mapping.slot);
		if (slot == null || slot->IsEmpty) return Status.Empty;
		if (slot->CommandType == RaptureHotbarModule.HotbarSlotType.CraftAction) return Status.HotbarCastable;
		if (!slot->IsSlotUsable(slot->ApparentSlotType, slot->ApparentActionId)) return Status.HotbarUnusable;
		if (this.action->IsRecastTimerActive(ActionType.Action, slot->ApparentActionId)) return Status.HotbarCooldown;
		if (!slot->IsSlotActionTargetInRange()) return Status.HotbarOutOfRange;

		return Status.HotbarCastable;
	}

	public Modifier modifier(Configuration.Mapping mapping) {
		if (mapping.section > Configuration.Section.PetHotbar || mapping.slot < 0 || mapping.slot > 11) return Modifier.None;

		var slot = (mapping.section == Configuration.Section.PetHotbar ? this.hotbar->PetHotbar : this.hotbar->Hotbars[(int)mapping.section]).GetHotbarSlot((uint)mapping.slot);
		if (slot == null || slot->IsEmpty) return Modifier.None;
		if (this.action->IsActionHighlighted(ActionType.Action, slot->ApparentActionId)) return Modifier.Combo;
		return Modifier.None;
	}

	public bool retriggerable(Configuration.Mapping mapping) {
		if (mapping.section > Configuration.Section.PetHotbar || mapping.slot < 0 || mapping.slot > 11) return false;

		var slot = (mapping.section == Configuration.Section.PetHotbar ? this.hotbar->PetHotbar : this.hotbar->Hotbars[(int)mapping.section]).GetHotbarSlot((uint)mapping.slot);
		if (slot == null || slot->IsEmpty) return false;
		return slot->CommandType == RaptureHotbarModule.HotbarSlotType.Action || slot->CommandType == RaptureHotbarModule.HotbarSlotType.Item;
	}

	private void cast(Configuration.Section hotbar, int index) {
		if (hotbar < 0 || (int)hotbar > 10) {
			Plugin.Log.Error($"out of range hotbar: {hotbar}");
			return;
		}
		if (index < 0 || index > 11) {
            Plugin.Log.Error($"out of range hotbar slot: {index}");
			return;
		}

		var slot = (hotbar == Configuration.Section.PetHotbar ? this.hotbar->PetHotbar : this.hotbar->Hotbars[(int)hotbar]).GetHotbarSlot((uint)index);
		if (slot == null) return;
		Plugin.Log.Verbose($"command type {slot->CommandType}, slot type {slot->ApparentSlotType}");
		this.hotbar->ExecuteSlot(slot);
	}

	private void individualMacro(int index) {
		if(index < 0 || index > this.macro->Individual.Length) return;
		var ptr = this.macro->Individual.GetPointer(index);
		if (ptr == null) return;
		this.shell->ExecuteMacro(ptr);
	}

	private void sharedMacro(int index) {
		if(index < 0 || index > this.macro->Individual.Length) return;
		var ptr = this.macro->Shared.GetPointer(index);
		if (ptr == null) return;
		this.shell->ExecuteMacro(ptr);
	}

	private void command(string command) {
		var str = new Utf8String(command);
		this.shell->ExecuteCommandInner(&str, UIModule.Instance());
	}
}