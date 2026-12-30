using System;
using System.Collections.Generic;
using System.Linq;
using BattleheartMods;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

/// <summary>Opens a grid with every item in the game. A click puts one in the inventory.</summary>
[BepInPlugin("de.mrkoby07.bhl.itemspawner", "BHL Item Spawner", "1.0.0")]
[BepInDependency(Library.Guid)]
public class ItemPlugin : BaseUnityPlugin
{
    private ConfigEntry<KeyCode> key;

    private static ManualLogSource log;
    private void Awake()
    {
        log = Logger;
        key = Config.Bind("General", "Key", KeyCode.F8, "Opens and closes the grid.");
    }

    public static void Say(string text)
    {
        log.LogInfo(text);
    }

    private void Update()
    {
        if (Input.GetKeyDown(key.Value)) OpenMenu();
    }

    /// <summary>The mod menu calls this for its "Open" button.</summary>
    public void OpenMenu()
    {
        if (Panel.Playing()) Panel.Toggle<ItemPanel>();
    }
}

/// <summary>The grid. It reads the game's list when it opens, so items added by other mods are in it too.</summary>
public class ItemPanel : Panel
{
    // The game's order of item types is by when they were made. This one keeps related things together.
    private static readonly string[] Types =
    {
        "sword", "axe", "mace", "dagger", "fist", "sword2", "axe2", "mace2", "bow", "staff", "shield", "heavyArmor", "lightArmor", "trinket"
    };
    private static readonly string[] TypeNames =
    {
        "Sword", "Axe", "Mace", "Dagger", "Fist weapon", "Two-handed sword", "Two-handed axe", "Two-handed mace", "Bow", "Staff", "Shield", "Heavy armor", "Light armor", "Trinket"
    };

    /// <summary>Pictures stay loaded, so the grid is complete at once from the second time on.</summary>
    private static readonly Dictionary<string, Texture> Icons = new Dictionary<string, Texture>();

    private Traverse[] items;
    private int hovered = -1;

    private void Start()
    {
        Title = "All Items";
        items = Sorted((Array)Traverse.Create(Game("Database")).Field("items").GetValue());
    }

    /// <summary>All items by type, then from weak to strong.</summary>
    public static Traverse[] Sorted(Array all)
    {
        return all.Cast<object>().Select(Traverse.Create)
            .OrderBy(i => Array.IndexOf(Types, i.Field("itemType").GetValue().ToString()))
            .ThenBy(i => Convert.ToInt32(i.Field("priceTier").GetValue()))
            .ThenBy(i => i.Field("sellPrice").GetValue<float>()).ToArray();
    }

    /// <summary>Puts one more into the inventory. That is all the game does itself when something drops.</summary>
    public static void Give(Traverse item)
    {
        var quantity = item.Field("quantity");
        quantity.SetValue(quantity.GetValue<int>() + 1);
    }

    protected override void Update()
    {
        base.Update();
        // A few pictures per frame: loading all 200 at once would freeze the game for a moment.
        var stop = Time.realtimeSinceStartup + .008f;
        foreach (var item in items)
        {
            var path = item.Field("icon").GetValue<string>();
            if (Icons.ContainsKey(path)) continue;
            Icons[path] = Resources.Load(path) as Texture;
            if (Time.realtimeSinceStartup > stop) return;
        }
    }

    protected override void Draw()
    {
        var space = new Rect(28, 62, Width - 56, 452);
        // The biggest slots with which everything fits without scrolling.
        var size = 80f;
        while (Mathf.Floor(space.width / size) * Mathf.Floor(space.height / size) < items.Length) size--;
        var columns = Mathf.FloorToInt(space.width / size);
        var left = space.x + (space.width - columns * size) / 2;

        var over = -1;
        for (var i = 0; i < items.Length; i++)
        {
            var place = new Rect(left + i % columns * size, space.y + i / columns * size, size, size);
            if (Over(place)) over = i;
            else DrawItem(items[i], place);
        }
        // Drawn last, so that its glow lies on top of the slots around it.
        if (over >= 0 && DrawItem(items[over], new Rect(left + over % columns * size, space.y + over / columns * size, size, size)))
        {
            Give(items[over]);
            ItemPlugin.Say("Gave " + items[over].Field("itemName").GetValue<string>());
            Sound();
        }
        if (Event.current.type == EventType.Repaint && over >= 0) hovered = over;

        if (hovered < 0)
        {
            Write(new Rect(40, 550, Width - 80, 150), "Click an item to get it.", 28, Ink, TextAnchor.MiddleCenter);
            return;
        }
        var item = items[hovered];
        Write(new Rect(40, 544, Width - 260, 36), item.Field("itemName").GetValue<string>(), 30, Ink, TextAnchor.MiddleLeft);
        Write(new Rect(Width - 210, 544, 170, 36), "You have " + item.Field("quantity").GetValue<int>(), 24, Ink, TextAnchor.MiddleRight);
        Write(new Rect(40, 580, Width - 80, 30), Facts(item), 22, Ink, TextAnchor.MiddleLeft);
        Write(new Rect(40, 614, Width - 80, 84), item.Field("description").GetValue<string>(), 22, Ink, TextAnchor.UpperLeft, true);
    }

    private static bool DrawItem(Traverse item, Rect place)
    {
        Texture icon;
        Icons.TryGetValue(item.Field("icon").GetValue<string>(), out icon);
        var pressed = Slot(place, icon);
        var count = item.Field("quantity").GetValue<int>();
        if (count > 0)
        {
            var corner = new Rect(place.x + 4, place.yMax - 21, place.width - 7, 20);
            Write(new Rect(corner.x + 1, corner.y + 1, corner.width, corner.height), count.ToString(), 19, Color.black, TextAnchor.LowerRight);
            Write(corner, count.ToString(), 19, Color.white, TextAnchor.LowerRight);
        }
        return pressed;
    }

    /// <summary>Type, strength and requirements in one line.</summary>
    public static string Facts(Traverse item)
    {
        var text = TypeNames[Array.IndexOf(Types, item.Field("itemType").GetValue().ToString())];
        var power = item.Field("weaponPower").GetValue<int>();
        var armor = item.Field("armor").GetValue<int>();
        if (power > 0) text += ", " + power + " damage";
        if (armor > 0) text += ", " + armor + " armor";
        var needs = new[] { "LVL", "STR", "DEX", "INT", "SKL", "END", "CHA" }
            .Select(n => new { n, v = item.Field("prereqs").Field(n).GetValue<int>() }).Where(x => x.v > (x.n == "LVL" ? 1 : 0))
            .Select(x => (x.n == "LVL" ? "level" : x.n) + " " + x.v).ToArray();
        return needs.Length > 0 ? text + ". Needs " + string.Join(", ", needs) : text;
    }
}
