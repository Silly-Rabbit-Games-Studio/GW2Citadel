using System.Collections.Generic;

namespace GW2Citadel.Core;

public static class ProfessionCatalog
{
	private static readonly Dictionary<uint, string> Core = new Dictionary<uint, string>
	{
		[1u] = "Guardian",
		[2u] = "Warrior",
		[3u] = "Engineer",
		[4u] = "Ranger",
		[5u] = "Thief",
		[6u] = "Elementalist",
		[7u] = "Mesmer",
		[8u] = "Necromancer",
		[9u] = "Revenant"
	};

	private static readonly Dictionary<uint, string> Elite = new Dictionary<uint, string>
	{
		[5u] = "Druid",
		[7u] = "Daredevil",
		[18u] = "Berserker",
		[27u] = "Dragonhunter",
		[34u] = "Reaper",
		[40u] = "Chronomancer",
		[43u] = "Scrapper",
		[48u] = "Tempest",
		[52u] = "Herald",
		[55u] = "Soulbeast",
		[56u] = "Weaver",
		[57u] = "Holosmith",
		[58u] = "Deadeye",
		[59u] = "Mirage",
		[60u] = "Scourge",
		[61u] = "Spellbreaker",
		[62u] = "Firebrand",
		[63u] = "Renegade",
		[64u] = "Harbinger",
		[65u] = "Willbender",
		[66u] = "Virtuoso",
		[67u] = "Catalyst",
		[68u] = "Bladesworn",
		[69u] = "Vindicator",
		[70u] = "Mechanist",
		[71u] = "Specter",
		[72u] = "Untamed",
		[73u] = "Troubadour",
		[74u] = "Paragon",
		[75u] = "Amalgam",
		[76u] = "Ritualist",
		[77u] = "Antiquary",
		[78u] = "Galeshot",
		[79u] = "Conduit",
		[80u] = "Evoker",
		[81u] = "Luminary"
	};

	public static string Display(uint profession, uint elite)
	{
		if (Elite.TryGetValue(elite, out string? value))
		{
			if (!Core.TryGetValue(profession, out string? value2))
			{
				return value;
			}
			return value2 + " • " + value;
		}
		if (Core.TryGetValue(profession, out string? value3))
		{
			return value3;
		}
		if (profession != 0)
		{
			return $"Profession {profession}";
		}
		return "Unknown";
	}
}
