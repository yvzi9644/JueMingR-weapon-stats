using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal sealed class NativeCompanionSupplyMenuChecks
    {
        private readonly object window, host;
        private readonly Guid id;
        private readonly Action<Vector2, bool, Keys[], int> frame;
        private readonly Action<string> click, capture;
        private readonly Action prepare;
        private static readonly Keys[] Neutral = Array.Empty<Keys>();

        internal NativeCompanionSupplyMenuChecks(object window, object host, Guid id, Action<Vector2, bool, Keys[], int> frame,
            Action<string> click, Action prepare, Action<string> capture)
        {
            this.window = window; this.host = host; this.id = id;
            this.frame = frame; this.click = click; this.prepare = prepare; this.capture = capture;
        }

        internal static void LoadIcons(ProbeGraphics graphics, object host)
        {
            var catalog = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionSupplyCatalog", true);
            var options = AccessTools.Method(catalog, "Options");
            var textures = new SortedSet<int>();
            foreach (var kind in Enum.GetValues(options.GetParameters()[0].ParameterType))
            {
                var definitions = (IEnumerable)options.Invoke(null, new[] { kind });
                textures.UnionWith(definitions.Cast<object>().Select(option => ((Item)Get(option, "Icon")).type));
            }
            graphics.LoadItemTextures(textures);
            Console.WriteLine("SUPPLY-MENU-XNB item IDs=" + string.Join(",", textures));
        }

        private CompanionBehavior Behavior => NativeCompanionConfigurationChecks.Profile(host, id).Behavior;
        private object[] Cards => ((IEnumerable)Get(window, "supplyCells")).Cast<object>().ToArray();
        private static int[] Types(object card) => (int[])Get(Get(card, "Option"), "Types");
        private object Card(int type) => Cards.Single(card => Types(card).Contains(type));
        private object[] PaneCards(string pane) => ((IEnumerable)Get(Get(window, pane), "Cards")).Cast<object>().ToArray();
        private static Vector2 Center(object rect) => NativeToolsUiChecks.Point(rect);
        private void ObserveStock()
        {
            AccessTools.Field(typeof(Main), "_gameUpdateCount").SetValue(null, Main.GameUpdateCount + 20);
            prepare();
        }
        private void PointAt(object card) => frame(Center(Get(card, "Rect")), false, Neutral, 0);
        private void ClickRect(object rect)
        {
            var point = Center(rect);
            frame(point, false, Neutral, 0); frame(point, true, Neutral, 0); frame(point, false, Neutral, 0);
            PlayerInput.Triggers.Current.CopyInto(Main.LocalPlayer);
            Require(!Main.LocalPlayer.controlUseItem && !Main.LocalPlayer.controlUseTile && !Main.mouseLeft,
                "the supply popup owns its full physical click");
        }
        private void ClickCard(int type) => ClickRect(Get(Card(type), "Rect"));
        private void Close()
        {
            ClickRect(Get(window, "supplyClose"));
            Require(!(bool)Get(window, "SupplyPopupVisible") && (bool)Get(window, "Visible"), "the large close cross retires only supply configuration");
        }

        private void CheckNursePayment(Player body)
        {
            const string entry = "config-Nurse/配置/";
            var popup = Get(window, "nursePaymentPopup");
            Require(Behavior.AllowNurse && !Behavior.FurnitureEnabled, "nurse treatment and furniture retain their independent defaults");
            Require(Equals(Call(host, "NursePlayerCoins", id), true), "a valid activation allows the player's shortfall funding by default");
            var human = Main.LocalPlayer;
            var oldHumanCoin = human.inventory[50]; var oldAiCoin = body.inventory[50];
            var oldNurse = Main.npc[0]; int oldLife = body.statLife;
            try
            {
                var nurse = new NPC();
                nurse.SetDefaults(NPCID.Nurse);
                nurse.whoAmI = 0; nurse.active = true; nurse.position = body.position + new Vector2(24, 0);
                Main.npc[0] = nurse;
                body.statLife = Math.Max(1, body.statLifeMax2 - 40);
                human.inventory[50] = new Item(ItemID.GoldCoin);
                body.inventory[50] = new Item(ItemID.CopperCoin);
                int injured = body.statLife;
                long humanCoins = NativeRecoveryServiceChecks.Total(human), aiCoins = NativeRecoveryServiceChecks.Total(body);

                click(entry);
                Require((bool)Get(popup, "Visible"), "nurse payer permission opens from the nurse configuration row");
                foreach (bool expected in new[] { false, true })
                {
                    ClickRect(Get(popup, "toggle"));
                    Require(Equals(Call(host, "NursePlayerCoins", id), expected) && Behavior.AllowNurse &&
                        body.statLife == injured && NativeRecoveryServiceChecks.Total(human) == humanCoins &&
                        NativeRecoveryServiceChecks.Total(body) == aiCoins,
                        "one toggle denies then allows funding without treating, paying, or changing the treatment setting");
                }
                ClickRect(Get(popup, "close"));
                Require(!(bool)Get(popup, "Visible"), "the nurse payer window closes independently");
            }
            finally
            {
                human.inventory[50] = oldHumanCoin; body.inventory[50] = oldAiCoin;
                Main.npc[0] = oldNurse; body.statLife = oldLife;
            }

            // Reuse the other real profile so an actual recall/rejoin cannot
            // replace the body borrowed by the rest of the configuration probe.
            Guid other = ((IEnumerable)Get(host, "Profiles")).Cast<CompanionProfile>().Single(p => p.Id != id).Id;
            void RecallOther()
            {
                Require((bool)Call(host, "Recall", other), "the nurse capture fixture can recall its alternate actor");
                NativeQuickItemChecks.Until(() =>
                {
                    Call(host, "Update", (ulong)Main.GameUpdateCount);
                    return !(bool)Call(host, "IsJoined", other);
                });
            }
            Require((bool)Call(host, "Join", other), "the alternate nurse capture profile has a real activation");
            try
            {
                click("profile:" + other + "/"); click(entry);
                var point = Center(Get(popup, "toggle"));
                var oldBody = Call(host, "GetBody", other);
                long oldActivation = (long)Call(host, "ActivationGeneration", other);
                frame(point, false, Neutral, 0); frame(point, true, Neutral, 0);
                Require((bool)Get(popup, "Captured") && Equals(Call(host, "NursePlayerCoins", other), true),
                    "holding the toggle captures the old activation without changing permission on press");
                RecallOther();
                Require((bool)Call(host, "Join", other) && !ReferenceEquals(Call(host, "GetBody", other), oldBody) &&
                    (long)Call(host, "ActivationGeneration", other) != oldActivation && Equals(Call(host, "NursePlayerCoins", other), true),
                    "the same profile can rejoin with a new body, activation, and default funding");
                frame(point, false, Neutral, 0);
                Require(!(bool)Get(popup, "Visible") && Equals(Call(host, "NursePlayerCoins", other), true) &&
                    Equals(Call(host, "NursePlayerCoins", id), true), "releasing a captured toggle cannot change the replacement actor or its neighbor");
            }
            finally
            {
                if ((bool)Call(host, "IsJoined", other)) RecallOther();
                click("profile:" + id + "/");
            }
        }

        internal void CheckWide(Player body)
        {
            var panel = Get(window, "panel");
            var parentMaximum = Get(window, "bodyMaximum");
            CheckNursePayment(body);
            click("config-Life/关闭/"); click("config-Furniture/开启/");
            Require(!Behavior.HealthRecoveryEnabled && Behavior.AllowNurse && Behavior.FurnitureEnabled, "nurse and furniture have independent parent rows beside potion recovery");
            click("config-Nurse/关闭/"); click("config-Furniture/关闭/");
            click("config-Life/快速/"); click("config-Life/配置/");
            Require((bool)Get(window, "SupplyPopupVisible") && (float)Get(Get(window, "supplyPanel"), "Width") < (float)Get(panel, "Width") - 40 &&
                Get(window, "bodyMaximum").Equals(parentMaximum), "a compact independent icon menu leaves parent height and scroll extent untouched");
            Require(Behavior.HealthRecoveryMode == CompanionHealthRecoveryMode.Fast && !Behavior.AllowNurse &&
                Get(Get(Get(window, "supplyAvailable"), "View"), "Y").Equals(Get(Get(window, "supplyTitleRect"), "Bottom")) &&
                Cards.All(card => Types(card).All(type => ContentSamples.ItemsByType[type].healLife > 0)),
                "the healing grid starts directly below its title, contains only healing items and leaves the nurse button on the parent");
            ClickCard(ItemID.HealingPotion);
            Require(Behavior.ExcludedHealingTypes.Contains(ItemID.HealingPotion), "an absent healing potion can be unchecked in its icon grid");
            PointAt(Card(ItemID.HealingPotion)); capture("companion-config-heal-modes");

            var assembly = host.GetType().Assembly;
            string configuration = assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;
            Require(configuration == "Debug" || configuration == "Release",
                "the actual supply-menu Host declares a supported build configuration");
            if (configuration == "Debug")
            {
                var icons = Get(window, "supplyIcons");
                object layoutBuilds = Get(icons, "VisibleSetBuilds"), loads = Get(icons, "IconLoads");
                for (int i = 0; i < 100; i++) prepare();
                Require(Get(icons, "VisibleSetBuilds").Equals(layoutBuilds) && Get(icons, "IconLoads").Equals(loads),
                    "an unchanged supply window keeps its visible projection and borrowed icons");
                Console.WriteLine($"SUPPLY-MENU workload counters passed on Debug Host MVID={assembly.ManifestModule.ModuleVersionId}");
            }
            else
                Console.WriteLine($"SUPPLY-MENU Debug workload counters not executed on Release Host MVID={assembly.ManifestModule.ModuleVersionId}");
            frame(Vector2.Zero, false, new[] { Keys.Escape }, 0); frame(Vector2.Zero, false, Neutral, 0);
            Require(!(bool)Get(window, "SupplyPopupVisible") && (bool)Get(window, "Visible"), "Escape closes only the supply popup");

            click("config-Mana/关闭/"); click("config-Mana/配置/"); ClickCard(ItemID.ManaPotion);
            Require(!Behavior.ManaRecoveryEnabled && Behavior.ExcludedManaTypes.Contains(ItemID.ManaPotion) && Behavior.ExcludedHealingTypes.Contains(ItemID.HealingPotion),
                "the independent mana grid edits only its list even with automation off");
            Close();
            click("config-Growth/关闭/"); click("config-Growth/配置/"); ClickCard(ItemID.LifeCrystal);
            Require(Behavior.BuffEnabled && !Behavior.GrowthEnabled && Behavior.AllowedGrowthTypes.SequenceEqual(new[] { (int)ItemID.LifeCrystal }) &&
                ((string)Get(Card(ItemID.LifeCrystal), "Detail")).Contains("缺货"), "the growth grid retains missing allowed growth items");
            int life = body.statLifeMax;
            body.statLifeMax = 400;
            ObserveStock(); PointAt(Card(ItemID.LifeCrystal));
            Require(((string)Get(Card(ItemID.LifeCrystal), "Detail")).Contains("已完成"), "native growth completion is visible independently of the lifetime permission");
            capture("companion-config-growth");
            body.statLifeMax = life; Close();

            Require(Get(window, "panel").Equals(panel) && Get(window, "bodyMaximum").Equals(parentMaximum), "healing, mana and growth menus preserve the parent geometry");
        }

        private bool BuffPermissions(params int[] expected) => Behavior.AllowedBuffTypes.OrderBy(type => type)
            .SequenceEqual(expected.OrderBy(type => type));

        private void AssertBuffCard(int type, bool chosen, int stock)
        {
            var card = Card(type);
            var icon = (Item)Get(Get(card, "Option"), "Icon");
            string detail = (string)Get(card, "Detail");
            Require(Types(card).SequenceEqual(new[] { type }) && icon.type == type &&
                detail.StartsWith(Lang.GetItemNameValue(type) + " · ", StringComparison.Ordinal) &&
                (bool)Get(card, "ChosenPane") == chosen && (bool)Get(card, "Allowed") == chosen &&
                (int)Get(card, "Stock") == stock && detail.EndsWith(stock == 0 ? "缺货" : "队友持有 " + stock, StringComparison.Ordinal),
                "the exact native item has its own name, icon, permission pane and AI stock: " + type);
        }

        internal void CheckBuff(Player body)
        {
            var parent = Get(window, "panel");
            var parentMaximum = Get(window, "bodyMaximum");
            const int unknown = 90001, bagSlot = 36, blockedSlot = 37;
            var human = Main.LocalPlayer;
            var oldHumanItems = human.inventory.Skip(20).Take(3).ToArray();
            var oldAiItems = body.inventory.Skip(30).Take(8).ToArray();
            var oldHumanVault = human.bank4.item.Take(2).ToArray();
            var oldAiVault = body.bank4.item.Take(2).ToArray();
            var oldHumanVaultGate = human.disableVoidBag; var oldAiVaultGate = body.disableVoidBag;
            bool oldBlocked = body.inventoryChestStack[blockedSlot];
            var oldBehavior = Behavior;
            try
            {
                human.inventory[20] = new Item(ItemID.NightOwlPotion);
                human.inventory[21] = new Item(ItemID.VoidLens);
                human.inventory[22] = new Item(ItemID.IronskinPotion) { stack = 11 };
                human.bank4.item[0] = new Item(ItemID.RegenerationPotion) { stack = 7 };
                human.bank4.item[1] = new Item(ItemID.SpelunkerPotion) { stack = 9 };
                body.inventory[30] = new Item(ItemID.PumpkinPie) { stack = 3 };
                body.inventory[31] = new Item(ItemID.SeafoodDinner) { stack = 4 };
                body.inventory[32] = new Item(ItemID.LuckPotionLesser);
                body.inventory[33] = new Item(ItemID.LuckPotion);
                body.inventory[34] = new Item(ItemID.LuckPotionGreater) { stack = 2 };
                body.inventory[35] = new Item(ItemID.IronskinPotion) { stack = 2 };
                body.inventory[bagSlot] = new Item(ItemID.VoidLens);
                body.inventory[blockedSlot] = new Item(ItemID.SwiftnessPotion) { stack = 3 };
                body.bank4.item[0] = new Item(ItemID.IronskinPotion) { stack = 5 };
                body.bank4.item[1] = new Item(ItemID.SpelunkerPotion) { stack = 6 };
                human.disableVoidBag = body.disableVoidBag = -1;
                body.inventoryChestStack[blockedSlot] = true;
                Require(body.useVoidBag() && human.useVoidBag(), "the fixture starts with two separately accessible Void Vaults");

                var saved = oldBehavior.Clone();
                saved.AllowedBuffTypes = new int[] { ItemID.Apple, ItemID.IronskinPotion, ItemID.RegenerationPotion, unknown };
                Require((bool)Call(host, "SetBehavior", id, saved), "seed known and unknown saved item permissions");
                click("config-Buff/配置/");
                AssertBuffCard(ItemID.Apple, chosen: true, stock: 0);
                AssertBuffCard(ItemID.PumpkinPie, chosen: false, stock: 3);
                AssertBuffCard(ItemID.SeafoodDinner, chosen: false, stock: 4);
                AssertBuffCard(ItemID.IronskinPotion, chosen: true, stock: 7);
                AssertBuffCard(ItemID.RegenerationPotion, chosen: true, stock: 0);
                AssertBuffCard(ItemID.SpelunkerPotion, chosen: false, stock: 6);
                Require(!PaneCards("supplyAvailable").Any(card => Types(card).Any(type =>
                        type == ItemID.NightOwlPotion || type == ItemID.SwiftnessPotion || saved.AllowedBuffTypes.Contains(type))) &&
                    !PaneCards("supplyChosen").Any(card => Types(card).Contains(unknown)) && BuffPermissions(saved.AllowedBuffTypes),
                    "unselected stock excludes the owner's items, reserved AI slots, and saved types; opening preserves unknown permissions");
                PointAt(Card(ItemID.IronskinPotion)); capture("companion-config-buff-owned-stock");

                body.inventory[bagSlot] = new Item(ItemID.ClosedVoidBag);
                Require(!body.useVoidBag() && human.useVoidBag(), "closing the AI bag does not close the owner's bag");
                ObserveStock();
                AssertBuffCard(ItemID.IronskinPotion, chosen: true, stock: 2);
                Require(!PaneCards("supplyAvailable").Any(card => Types(card).Contains(ItemID.SpelunkerPotion)) &&
                    BuffPermissions(saved.AllowedBuffTypes), "the closed AI Vault loses its candidates without falling back to the owner's open Vault or changing preferences");

                body.inventoryChestStack[blockedSlot] = false;
                ObserveStock();
                AssertBuffCard(ItemID.SwiftnessPotion, chosen: false, stock: 3);
                var point = Center(Get(Card(ItemID.SwiftnessPotion), "Rect"));
                frame(point, false, Neutral, 0); frame(point, true, Neutral, 0);
                uint pressTick = Main.GameUpdateCount;
                body.inventoryChestStack[blockedSlot] = true;
                frame(point, false, Neutral, 0);
                Require(Main.GameUpdateCount == pressTick && BuffPermissions(saved.AllowedBuffTypes) &&
                    !PaneCards("supplyAvailable").Any(card => Types(card).Contains(ItemID.SwiftnessPotion)),
                    "a slot reserved between press and release cannot add its stale candidate even before the next stock observation");

                ClickCard(ItemID.PumpkinPie);
                AssertBuffCard(ItemID.PumpkinPie, chosen: true, stock: 3);
                AssertBuffCard(ItemID.SeafoodDinner, chosen: false, stock: 4);
                Require(BuffPermissions(ItemID.Apple, ItemID.PumpkinPie, ItemID.IronskinPotion, ItemID.RegenerationPotion, unknown),
                    "adding a food selects exactly that item and preserves all other permissions");
                ClickCard(ItemID.PumpkinPie);
                AssertBuffCard(ItemID.PumpkinPie, chosen: false, stock: 3);
                ClickCard(ItemID.RegenerationPotion);
                Require(BuffPermissions(ItemID.Apple, ItemID.IronskinPotion, unknown) &&
                    !PaneCards("supplyAvailable").Any(card => Types(card).Contains(ItemID.RegenerationPotion)),
                    "a missing saved potion is removable and does not become a candidate from the owner's stack");

                AssertBuffCard(ItemID.LuckPotionLesser, chosen: false, stock: 1);
                AssertBuffCard(ItemID.LuckPotion, chosen: false, stock: 1);
                AssertBuffCard(ItemID.LuckPotionGreater, chosen: false, stock: 2);
                ClickCard(ItemID.IronskinPotion);
                ClickCard(ItemID.LuckPotionGreater);
                AssertBuffCard(ItemID.LuckPotionGreater, chosen: true, stock: 2);
                Require(BuffPermissions(ItemID.Apple, ItemID.LuckPotionGreater, unknown),
                    "granting greater luck does not grant the other strengths or remove unrelated saved types");
                var actor = Call(host, "Owned", body);
                var chooser = AccessTools.Method(host.GetType(), "ChooseQuick");
                object kind = Enum.Parse(chooser.GetParameters()[1].ParameterType, "Buff");
                Func<object> choose = () => chooser.Invoke(host, new[] { actor, kind, 0, false });
                Require(ReferenceEquals(Get(choose(), "Item"), body.inventory[34]), "the running actor selects the allowed strength and skips earlier forbidden potions");
                Require(body.FindBuffIndex(BuffID.Lucky) < 0, "the isolated actor starts without an active luck effect");
                body.AddBuff(BuffID.Lucky, 600);
                try { Require(!(bool)Get(choose(), "Found"), "an active native luck effect still prevents a second same-effect potion"); }
                finally { body.ClearBuff(BuffID.Lucky); }
                PointAt(Card(ItemID.LuckPotionGreater)); capture("companion-config-buff-panes");
                ClickCard(ItemID.Apple);
                Require(BuffPermissions(ItemID.LuckPotionGreater, unknown), "removing one absent food leaves the exact luck permission and unknown item intact");
                Close();
            }
            finally
            {
                Array.Copy(oldHumanItems, 0, human.inventory, 20, oldHumanItems.Length);
                Array.Copy(oldAiItems, 0, body.inventory, 30, oldAiItems.Length);
                Array.Copy(oldHumanVault, human.bank4.item, oldHumanVault.Length);
                Array.Copy(oldAiVault, body.bank4.item, oldAiVault.Length);
                human.disableVoidBag = oldHumanVaultGate; body.disableVoidBag = oldAiVaultGate;
                body.inventoryChestStack[blockedSlot] = oldBlocked;
                Require((bool)Call(host, "SetBehavior", id, oldBehavior), "the fixture restores the original AI inventory and preferences");
            }
            Require(Get(window, "panel").Equals(parent) && Get(window, "bodyMaximum").Equals(parentMaximum),
                "buff selection and available-stock changes preserve parent geometry");
            Console.WriteLine("PASS companion buff menu uses only the selected AI's current stock, separate item permissions, and removable missing items.");
        }

        internal void CheckNarrow(Vector2 screen, Matrix matrix)
        {
            var panel = Get(window, "supplyPanel");
            var parent = Get(window, "panel"); var parentOffset = Get(window, "bodyOffset");
            Require((float)Get(panel, "X") >= 0 && (float)Get(panel, "Y") >= 0 &&
                (float)Get(panel, "Right") * matrix.M11 <= screen.X && (float)Get(panel, "Bottom") * matrix.M22 <= screen.Y,
                "the complete scaled popup is inside the real physical canvas");
            var available = Get(window, "supplyAvailable"); var chosen = Get(window, "supplyChosen");
            int[] stock = { ItemID.ObsidianSkinPotion, ItemID.RegenerationPotion, ItemID.SwiftnessPotion, ItemID.GillsPotion,
                ItemID.IronskinPotion, ItemID.ManaRegenerationPotion, ItemID.MagicPowerPotion, ItemID.FeatherfallPotion,
                ItemID.SpelunkerPotion, ItemID.InvisibilityPotion, ItemID.ShinePotion, ItemID.NightOwlPotion,
                ItemID.BattlePotion, ItemID.ThornsPotion, ItemID.WaterWalkingPotion, ItemID.ArcheryPotion };
            var body = (Player)Call(host, "GetBody", id);
            var original = Behavior;
            const int firstSlot = 20;
            var old = body.inventory.Skip(firstSlot).Take(stock.Length).ToArray();
            try
            {
                for (int i = 0; i < stock.Length; i++) body.inventory[firstSlot + i] = new Item(stock[i]);
                ObserveStock();
                int maximum = (int)Get(available, "Maximum");
                int[] candidates = PaneCards("supplyAvailable").Select(card => Types(card).Single()).ToArray();
                Require(maximum > 0 && stock.All(candidates.Contains),
                    "enough distinct items from the AI's real inventory require scrolling at narrow scale");
                var point = Center(Get(Card(ItemID.ObsidianSkinPotion), "Rect"));
                frame(point, false, Neutral, 0); frame(point, true, Neutral, 0);
                frame(point, true, Neutral, -120); frame(point, false, Neutral, 0);
                Require(BuffPermissions(original.AllowedBuffTypes), "scrolling with a card pressed cancels the old option");
                for (int row = (int)Get(available, "FirstRow"); row < maximum; row++)
                    frame(Center(Get(available, "View")), false, Neutral, -120);
                object last = PaneCards("supplyAvailable").Last();
                var lastRect = Get(last, "Rect");
                Require((int)Get(available, "FirstRow") == maximum && Cards.Contains(last) &&
                    (float)Get(lastRect, "Bottom") <= (float)Get(Get(available, "View"), "Bottom"),
                    "the last icon is visible and fully hittable by scrolling its actual pane");
                int type = Types(last).Single();
                ClickRect(lastRect);
                var selected = Card(type);
                Require(BuffPermissions(original.AllowedBuffTypes.Concat(new[] { type }).ToArray()) && (bool)Get(selected, "ChosenPane") &&
                    (float)Get(Get(selected, "Rect"), "X") >= (float)Get(Get(chosen, "View"), "X") &&
                    Get(window, "bodyOffset").Equals(parentOffset) && Get(window, "panel").Equals(parent),
                    "the scaled click moves exactly the last item to the selected pane while the parent stays fixed");
                PointAt(selected); capture("companion-config-narrow-buffs");
                Close();
            }
            finally
            {
                Array.Copy(old, 0, body.inventory, firstSlot, old.Length);
                Require((bool)Call(host, "SetBehavior", id, original), "the narrow fixture restores its AI inventory and preferences");
            }
        }
    }
}
