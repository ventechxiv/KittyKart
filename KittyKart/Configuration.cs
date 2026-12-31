using System;
using System.Collections.Generic;
using Dalamud.Configuration;
using KittyKart.Core;

namespace KittyKart;

/// <summary>Saved by number, so add new ones at the end.</summary>
public enum ThemeName { StrawberryMilk, MatchaCat, MidnightZoomies, BlueberryCream, LavenderNap, PeachTea, CocoaNight }

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    /// <summary>The open list. <see cref="Lists"/> has its name and the other ones.</summary>
    public List<CartEntry> Entries { get; set; } = [];
    public ListBook Lists { get; set; } = new();
    public ThemeName Theme { get; set; } = ThemeName.StrawberryMilk;
    public Coat Kitty { get; set; } = Coat.OrangeTabby;
    public bool UseHqIngredients { get; set; }
    public bool Repair { get; set; } = true;
    public bool ExtractMateria { get; set; }

    /// <summary>Send GatherBuddy Reborn fishing. Off means you catch the fish yourself.</summary>
    public bool CatchFish { get; set; } = true;

    /// <summary>A crafting run that was still going when the plugin closed.</summary>
    public string CraftingRun { get; set; } = "";
    /// <summary>The shared list you're on, or null.</summary>
    public SharedListSettings? Shared { get; set; }

    /// <summary>Shared lists the server doesn't know you've left yet.</summary>
    public List<Goodbye> Goodbyes { get; set; } = [];

    /// <summary>What friends on a shared list see you as. Asked for before sharing.</summary>
    public string Nickname { get; set; } = "";
    public string LastSeenChangelog { get; set; } = "";

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
