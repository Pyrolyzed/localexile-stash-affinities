using GameServer.Core.Protocol.Instance;

namespace StashAffinities;

/// <summary>What a character can no longer come by: demigod prizes, prophecy and retired league uniques, and bases whose league or
/// recipe is gone. From the Path of Exile Wiki's drop-disabled items as of 3.29, without those this server still gives out.</summary>
public static class Unobtainable
{
    static readonly HashSet<string> Uniques = new(new[]
    {
        "Amplification Rod", "Anatomical Knowledge", "Ancient Waystones", "Apparitions", "Arbitrary Tenets", "Asenath's Chant", "Assassin's Haste",
        "Black Thumb", "Blood Sacrifice", "Bold Undertakings", "Brawn", "Brittle Barrier", "Cassia's Pride", "Chaber Cairn", "Cheap Construction",
        "Chitus' Needle", "Clear Mind", "Cold Steel", "Collateral Damage", "Combustibles", "Conqueror's Efficiency", "Conqueror's Longevity",
        "Conqueror's Potency", "Corona Solaris", "Corrupted Energy", "Cragfall", "Crop Rotation", "Crystal Vault", "Crystallised Power", "Dance of Destruction",
        "Death's Opus", "Deidbellow", "Demigod's Beacon", "Demigod's Bounty", "Demigod's Dominance", "Demigod's Eye", "Demigod's Immortality",
        "Demigod's Presence", "Demigod's Stride", "Demigod's Touch", "Demigod's Triumph", "Destructive Play", "Dimensional Barrier", "Divine Inferno",
        "Doomfletch's Prism", "Dreadbeak", "Dreadsurge", "Duskblight", "El'Abin's Visage", "Eldritch Gaze", "Eldritch Knowledge", "Endless Tide",
        "Extreme Archaeology", "Ezomyte Hold", "Fight for Survival", "Fireborn", "First Snow", "Fox's Fortune", "Fragile Bloom", "From Dust", "Frostferno",
        "Frozen Trail", "Fungal Remission", "Geofri's Devotion", "Geofri's Legacy", "Glitterdisc", "Greedtrap", "Growing Agony", "Gruelling Gauntlet",
        "Hair Trigger", "Hazardous Research", "Honoured Alliance", "Hrimburn", "Hrimnor's Dirge", "Hungry Abyss", "Hyrri's Demise", "Immutable Dogma",
        "Inevitability", "Izaro's Dilemma", "Izaro's Turmoil", "Kaltensoul", "Kaom's Way", "Karui Charge", "Lord of Steel", "Loved by the Sun", "Lucid Dreams",
        "Malachai's Awakening", "Malicious Intent", "Mantra of Flames", "Martial Artistry", "Martyr's Crown", "Meticulous Appraiser", "Might and Influence",
        "Might in All Forms", "Mirebough", "Mutated Growth", "Ngamahu Tiki", "Omen on the Winds", "Ominous Silence", "Overwhelming Odds", "Panquetzaliztli",
        "Perceived Greatness", "Pitch Darkness", "Poacher's Aim", "Pugilist", "Queen's Escape", "Rapid Expansion", "Realm Ender", "Refiner's Bargain",
        "Ring of Blades", "Rolling Flames", "Rotting Legion", "Ruinous Wager", "Sacrificial Harvest", "Sanguine Gambol", "Sealed Domain", "Secular Focus",
        "Serle's Masterwork", "Servant of Order", "Shadow Shaping", "Shattered Chains", "Silverbough", "Singular Focus", "Smash and Grab", "Soul's Wick",
        "Speaker of the Dead", "Spine of the First Claimant", "Spire of Stone", "Spirit Guards", "Spirited Response", "Spreading Rot", "Static Electricity",
        "Steel Spirit", "Straight and Narrow", "Sudden Ignition", "Sunspite", "Survival Instincts", "Survival Secrets", "Survival Skills",
        "Talisman of the Victor", "The Dancing Duo", "The Effigon", "The Geomantic Gyre", "The Goddess Unleashed", "The Gryphon", "The Long Winter",
        "The Nomad", "The Oak", "The Peregrine", "The Redblade", "The Signal Fire", "The Stormwall", "The Tactician", "The Tempest", "The Vigil",
        "Thirst for Horrors", "Thorough Exploration", "Timeless Conflict", "Timetwist", "Trade Embargo", "Twist of Fate", "Twisted Wish", "Unending Nightmare",
        "Unstable Payload", "Untainted Paradise", "Vaal Sentencing", "Violent Dead", "Viper's Scales", "Voidheart", "Volley Fire", "Wall of Brambles",
        "Warlord's Reach", "Warrior's Tale", "Weight of Sin", "Weight of the Empire", "Well Supplied", "Wellspring of Creation", "Whakatutuki o Matua",
        "Wildfire", "Wildwrap", "Windshriek", "Winter Burial", "Winter's Bounty", "Worldcarver", "Wrath of the Cosmos",
    }.Select(UniqueCatalog.NameKey), StringComparer.OrdinalIgnoreCase);

    static readonly HashSet<string> Bases = new(new (string Folder, string[] Names)[]
    {
        ("Metadata/Items/Amulet/",
            ["AmuletVictor1"]),
        ("Metadata/Items/Amulets/",
            ["Amulet11"]),
        ("Metadata/Items/Armours/BodyArmours/",
            ["BodyDemigods1"]),
        ("Metadata/Items/Armours/Boots/",
            ["BootsDemigods1"]),
        ("Metadata/Items/Armours/Gloves/",
            ["GlovesDemigods1"]),
        ("Metadata/Items/Armours/Helmets/",
            ["HelmetDemigods1", "HelmetWreath1"]),
        ("Metadata/Items/Armours/Shields/",
            ["ShieldDemigods"]),
        ("Metadata/Items/Belts/",
            ["BeltDemigods1"]),
        ("Metadata/Items/Currency/Bestiary/",
            ["BestiaryNet1", "BestiaryNet10", "BestiaryNet11", "BestiaryNet2", "BestiaryNet3", "BestiaryNet4", "BestiaryNet5", "BestiaryNet6", "BestiaryNet7",
            "BestiaryNet8", "BestiaryNet9"]),
        ("Metadata/Items/Currency/",
            ["CurrencyAfflictionOrbHardMode", "CurrencyHarbingerBlessingBelt", "CurrencyHarbingerBlessingHelmet", "CurrencyHarbingerBlessingQuiver",
            "CurrencyHarbingerBlessingShield", "CurrencyHarbingerBlessingStaff", "CurrencyHarbingerBlessingSword", "CurrencyImprintOrb", "CurrencyPerandusCoin",
            "CurrencyRespecShapersOrb", "CurrencySealMapHigh", "CurrencySealMapLow", "CurrencySealMapMid", "CurrencyStrongboxQualityInfused"]),
        ("Metadata/Items/Currency/ScoutingReports/",
            ["AtlasScoutingReportBlighted", "AtlasScoutingReportBreachstone", "AtlasScoutingReportCorrupted", "AtlasScoutingReportDelirium",
            "AtlasScoutingReportExplorers", "AtlasScoutingReportGuardian", "AtlasScoutingReportJuiced", "AtlasScoutingReportMoreHidden", "AtlasScoutingReportUnique"]),
        ("Metadata/Items/DivinationCards/",
            ["DivinationCardBrokenPromises", "DivinationCardMagnumOpus", "DivinationCardParasiticPassengers", "DivinationCardSoulQuenched", "DivinationCardTheBargain",
            "DivinationCardTheCartographer", "DivinationCardTheCheater", "DivinationCardTheEmptiness", "DivinationCardTheLanding", "DivinationCardTheMaster",
            "DivinationCardTheObscured", "DivinationCardThePuzzle", "DivinationCardTheSustenance", "DivinationCardTheValleyOfSteelBoxes"]),
        ("Metadata/Items/Gems/",
            ["SkillGemVaalImmortalCall", "SkillGemVaalLightningWarp", "SupportGemAddedChaosDamagePlus", "SupportGemAddedColdDamagePlus",
            "SupportGemAddedFireDamagePlus", "SupportGemAddedLightningDamagePlus", "SupportGemAncestralCallPlus", "SupportGemArrowNovaPlus", "SupportGemBlasphemyPlus",
            "SupportGemBrutalityPlus", "SupportGemBurningDamagePlus", "SupportGemCastOnCritPlus", "SupportGemCastWhileChannellingPlus", "SupportGemChainPlus",
            "SupportGemColdPenetrationPlus", "SupportGemControlledDestructionPlus", "SupportGemCurseOnHitPlus", "SupportGemDeadlyAilmentsPlus",
            "SupportGemElementalFocusPlus", "SupportGemFirePenetrationPlus", "SupportGemForkPlus", "SupportGemGenerosityPlus", "SupportGemGreaterMultipleProjectilesPlus",
            "SupportGemIncreasedAreaOfEffectPlus", "SupportGemItemQuantity", "SupportGemLightningPenetrationPlus", "SupportGemMeleePhysicalDamagePlus",
            "SupportGemMeleeSplashPlus", "SupportGemMinionDamagePlus", "SupportGemMultistrikePlus", "SupportGemSpellCascadePlus", "SupportGemSpellEchoPlus",
            "SupportGemSwiftAfflictionPlus", "SupportGemUnboundAilmentsPlus", "SupportGemUnleashPlus", "SupportGemViciousProjectilesPlus",
            "SupportGemVoidManipulationPlus", "SupportGemWeaponElementalDamagePlus"]),
        ("Metadata/Items/Leaguestones/",
            ["AmbushLeaguestone", "AnarchyLeaguestone", "BeyondLeaguestone", "BloodlinesLeaguestone", "BreachLeaguestone", "DominationLeaguestone", "EssenceLeaguestone",
            "InvasionLeaguestone", "NemesisLeaguestone", "OnslaughtLeaguestone", "PerandusLeaguestone", "ProphecyLeaguestone", "RampageLeaguestone", "TempestLeaguestone",
            "TormentLeaguestone", "WarbandsLeaguestone"]),
        ("Metadata/Items/MapFragments/",
            ["340VaultKey", "ClassicVaultKey", "VaalVaultKey"]),
        ("Metadata/Items/Rings/",
            ["BreachRing", "RingDemigods1"]),
        ("Metadata/Items/Scarabs/",
            ["ScarabBeasts4a", "ScarabBeasts4b", "ScarabBeasts4c", "ScarabBeasts4d"]),
        ("Metadata/Items/UniqueFragments/",
            ["FragmentUniqueBelt1_1", "FragmentUniqueBelt1_2", "FragmentUniqueHelmet1_1", "FragmentUniqueHelmet1_2", "FragmentUniqueHelmet1_3", "FragmentUniqueQuiver1_1",
            "FragmentUniqueQuiver1_2", "FragmentUniqueQuiver1_3", "FragmentUniqueShield1_1", "FragmentUniqueShield1_2", "FragmentUniqueShield1_3",
            "FragmentUniqueShield1_4", "FragmentUniqueStaff1_1", "FragmentUniqueStaff1_2", "FragmentUniqueStaff1_3", "FragmentUniqueSword1_1", "FragmentUniqueSword1_2",
            "FragmentUniqueSword1_3"]),
        ("Metadata/items/Weapons/OneHandWeapons/OneHandSwords/",
            ["OneHandSwordDemigods1"]),
    }.SelectMany(g => g.Names.Select(n => g.Folder + n)), StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the item is one; null when it is unidentified and may be. A unique goes by its name: Blackgleam is still
    /// made on a retired quiver. One that a mod lets drop again is not.</summary>
    public static bool? Is(Source source, Item item)
    {
        if (source.Items.ByHash(item.TypeHash) is not { } type) return null;
        bool gone = Bases.Contains(type.Id) || !Catalogue.Obtainable(type);
        if (item.Rarity != ItemRarity.Unique) return gone;
        // Some uniques still come on a base that is otherwise gone.
        if (!item.Identified) return gone && !source.Uniques.All.Any(d => d.BaseTypeId == type.Id && !Gone(d)) ? true : null;
        return Legacy.DefinitionOf(source, item) is { } unique ? Gone(unique) : gone;
    }

    static bool Gone(UniqueCatalog.Definition unique) => unique.EncounterOnly && Uniques.Contains(UniqueCatalog.NameKey(unique.Name));
}
