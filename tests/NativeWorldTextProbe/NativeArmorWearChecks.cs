using System;
using HarmonyLib;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent.Achievements;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeArmorWearChecks
    {
        private static int transfers, achievements, destination, equipContext, transferContext;
        private static void Equip(int __2) { achievements++; equipContext = __2; }
        private static void Transfer(int __4, int __5) { transfers++; transferContext = __4; destination = __5; }

        internal static void Companion(object context, Player human, Player ai, object actor)
        {
            var owner = Get(context, "CombatExperiments");
            var hooks = actor.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionHooks", true);
            var enter = AccessTools.Method(hooks, "EnterWithPersonalItems");
            RevealForCompanion(context, human);
            var nativeHuman = human.armor[0]; var nativeAi = ai.armor[0];
            var socialAi = ai.armor[10]; var bagAi = ai.inventory[22];
            var candidate = new Item(ItemID.CopperHelmet);
            try
            {
                human.armor[0] = new Item(candidate.type);
                ai.armor[0] = new Item(candidate.type); ai.armor[10] = new Item(); ai.inventory[22] = candidate;
                for (int i = 3; i <= 5; i++) SetEffect(i, true);
                Require(ItemSlot.CanEquipInArmorSlot(human, candidate, 10) && !ItemSlot.CanEquipInArmorSlot(ai, candidate, 10),
                    "only the registered human accepts the duplicate with all three switches on");
                // This is the actual player substitution used by companion
                // inventory clicks. It makes Main.LocalPlayer alone insufficient.
                using ((IDisposable)enter.Invoke(null, new[] { actor }))
                {
                    Require(Main.LocalPlayer == ai && !ItemSlot.CanEquipInArmorSlot(ai, candidate, 10),
                        "the real companion does not borrow armor unlock during player substitution");
                    for (int i = 3; i <= 5; i++)
                        Require(!(bool)Call(owner, "IsEnabled", i) && !(bool)Call(owner, "CanConfigure", i),
                            "companion cannot use or edit equipment switch " + i);
                    ItemSlot.SwapEquip(ai.inventory, 0, 22);
                    Require(ai.inventory[22] == candidate && ai.armor[10].IsAir, "companion swap retains the native refusal");
                }
                Require(Main.LocalPlayer == human && ItemSlot.CanEquipInArmorSlot(human, candidate, 10),
                    "the human permission resumes after releasing the borrowed player slot");
            }
            finally
            {
                human.armor[0] = nativeHuman; ai.armor[0] = nativeAi; ai.armor[10] = socialAi; ai.inventory[22] = bagAi;
                for (int i = 3; i <= 5; i++) SetEffect(i, false);
            }
            void SetEffect(int field, bool on)
            {
                NativeQuickItemChecks.Until(() => { Call(owner, "Poll"); return (bool)Call(owner, "CanConfigure", field); });
                Call(owner, "Set", field, on);
                NativeQuickItemChecks.Until(() => { Call(owner, "Poll"); return (bool)Call(owner, "IsEnabled", field) == on; });
            }
        }

        // The unlock belongs to this process. The About window, viewport and
        // input sample do not: the next test uses real world Mouse2 gestures.
        private static void RevealForCompanion(object context, Player human)
        {
            var shell = Get(context, "Shell"); var state = Get(shell, "State"); var input = Get(context, "Input");
            var gameWindow = Get(input, "gameWindow");
            bool layers = (bool)Get(shell, "LayersReady"), ready = (bool)Get(state, "Ready"), visible = (bool)Get(state, "Visible");
            int page = (int)Get(state, "Page");
            float scroll = (float)Get(state, "Scroll"), x = (float)Get(state, "X"), y = (float)Get(state, "Y");
            float px = (float)Get(state, "PointerX"), py = (float)Get(state, "PointerY");
            var matrix = Main.UIScaleMatrix; var screen = PlayerInput.OriginalScreenSize; var scale = PlayerInput.RawMouseScale;
            var triggers = PlayerInput.Triggers; var mouse = PlayerInput.MouseInfo; var keyboard = Main.keyState;
            int wheel = PlayerInput.ScrollWheelDelta, uiWheel = PlayerInput.ScrollWheelDeltaForUI;
            bool focused = FocusHelper.IsSelectedApplication, over = human.mouseInterface, text = Main.mouseText;
            bool left = Main.mouseLeft, right = Main.mouseRight, leftUp = Main.mouseLeftRelease, rightUp = Main.mouseRightRelease;
            var access = Get(shell, "hiddenAccess");
            Require(!(bool)Get(access, "IsUnlocked"), "companion equipment fixture starts locked");
            NativeHiddenEntryChecks.Gesture gesture = null;
            try
            {
                PlayerInput.Triggers = new TriggersPack();
                PlayerInput.Triggers.Initialize();
                gesture = new NativeHiddenEntryChecks.Gesture(context);
                gesture.Reset();
                for (int i = 0; i < 5; i++) gesture.ClickTitle();
                Require((bool)Get(access, "IsUnlocked"), "five real title releases unlock the equipment controls");
                Call(state, "Close");
                // Let the shell retire its own release and hover claims before
                // restoring the outer sample. Never clear input ownership flags.
                gesture.Frame(1, 1);
                Require(!(bool)Get(state, "OwnsPointer") && !(bool)Get(state, "ConsumeLeft") &&
                    !(bool)Get(state, "ConsumeRight"), "the About page released both buttons");
            }
            finally
            {
                gesture?.Restore();
                Call(shell, "RestoreLeases");
                Set(input, "gameWindow", gameWindow);
                AccessTools.Field(typeof(Main), "_uiScaleMatrix").SetValue(null, matrix);
                AccessTools.Field(typeof(PlayerInput), "_originalScreenWidth").SetValue(null, (int)screen.X);
                AccessTools.Field(typeof(PlayerInput), "_originalScreenHeight").SetValue(null, (int)screen.Y);
                PlayerInput.RawMouseScale = scale; PlayerInput.Triggers = triggers;
                PlayerInput.MouseInfo = mouse; Main.keyState = keyboard;
                PlayerInput.ScrollWheelDelta = wheel; PlayerInput.ScrollWheelDeltaForUI = uiWheel;
                FocusHelper.IsSelectedApplication = focused; human.mouseInterface = over; Main.mouseText = text;
                Main.mouseLeft = left; Main.mouseRight = right; Main.mouseLeftRelease = leftUp; Main.mouseRightRelease = rightUp;
                Set(shell, "LayersReady", layers); Set(state, "Ready", ready);
                Set(state, "Page", page); Set(state, "Visible", visible);
                Set(state, "X", x); Set(state, "Y", y); Set(state, "PointerX", px); Set(state, "PointerY", py);
                if (visible) Call(Get(shell, "renderer"), "Prepare", state, screen.X, screen.Y, matrix.M11);
                Set(state, "Scroll", scroll);
            }
        }

        internal static void Run(object context)
        {
            var owner = Get(context, "CombatExperiments");
            var p = Main.LocalPlayer;
            var armor = p.armor; var inventory = p.inventory; var groups = p.Loadouts; int index = p.CurrentLoadoutIndex;
            var dye = p.dye; var hidden = p.hideVisibleAccessory; var trash = p.trashItem; var clone = Main.clientPlayer;
            var mouse = Main.mouseItem; var key = Main.keyState; int cursor = Main.cursorOverride, page = Main.EquipPageSelected;
            int use = p.itemTime, animation = p.itemAnimation;
            bool left = Main.mouseLeft, right = Main.mouseRight, leftUp = Main.mouseLeftRelease, rightUp = Main.mouseRightRelease;
            bool wasDead = p.dead, wasGhost = p.ghost;
            var audit = new Harmony("JueMingR.Tests.ArmorWear");
            try
            {
                var fresh = new Player();
                p.inventory = fresh.inventory; p.armor = fresh.armor; p.Loadouts = fresh.Loadouts; p.CurrentLoadoutIndex = 1;
                p.dye = fresh.dye; p.hideVisibleAccessory = fresh.hideVisibleAccessory; p.trashItem = new Item(); Main.clientPlayer = new Player();
                p.itemTime = p.itemAnimation = 0;
                Main.mouseItem = new Item(); Main.cursorOverride = 0; Main.keyState = new KeyboardState();
                Main.mouseLeft = Main.mouseRight = false;
                audit.Patch(AccessTools.Method(typeof(AchievementsHelper), nameof(AchievementsHelper.HandleOnEquip)),
                    prefix: new HarmonyMethod(typeof(NativeArmorWearChecks), nameof(Equip)));
                audit.Patch(AccessTools.Method(typeof(ItemSlot), nameof(ItemSlot.DisplayTransfer_TwoWay),
                    new[] { typeof(Item[]), typeof(int), typeof(int), typeof(Item[]), typeof(int), typeof(int) }),
                    prefix: new HarmonyMethod(typeof(NativeArmorWearChecks), nameof(Transfer)));

                Toggle(false);
                var first = p.armor[0] = new Item(ItemID.CopperHelmet);
                var second = p.inventory[22] = new Item(first.type);
                Require(!ItemSlot.CanEquipInArmorSlot(p, second, 10), "native duplicate helmet rejected when disabled");
                Right();
                Require(p.inventory[22] == second && p.armor[10].IsAir, "disabled right-click keeps the native refusal");
                Toggle(true);
                Require(ItemSlot.CanEquipInArmorSlot(p, second, 10) && !ItemSlot.CanEquipInArmorSlot(p, second, 11) &&
                    !ItemID.Sets.DualEquipArmor[first.type], "only the correct body part, with the native table untouched");
                var preview = new Player { whoAmI = p.whoAmI, active = true };
                preview.armor[0].SetDefaults(first.type);
                Require(!ItemSlot.CanEquipInArmorSlot(preview, second, 10), "same-ID preview cannot double equip");
                preview.whoAmI = 1;
                Require(!ItemSlot.CanEquipInArmorSlot(preview, second, 10), "remote body cannot double equip");
                p.dead = true; Right();
                Require(!(bool)Call(owner, "IsEnabled", 4) && p.inventory[22] == second, "dead player does not equip a duplicate");
                p.dead = false; p.ghost = true; Right();
                Require(!(bool)Call(owner, "IsEnabled", 4) && p.inventory[22] == second, "ghost does not equip a duplicate");
                p.ghost = false;
                var other = new[] { new Item(first.type) };
                Main.mouseRight = Main.mouseRightRelease = true; ItemSlot.RightClick(other, 0, 0); Main.mouseRight = false;
                ItemSlot.SwapEquip(p.inventory, 0, 22);
                Right(false); p.itemAnimation = 5; Right(); p.itemAnimation = 0;
                Require(other[0].type == first.type && p.inventory[22] == second && p.armor[10].IsAir,
                    "foreign container, direct swap, held input and item use do not trigger the exception");
                var shared = p.Loadouts[0].Armor[10] = new Item(ItemID.WoodHelmet) { favorited = true };
                Right();
                Require(p.GetEffectiveArmor(10) == shared && p.armor[10].IsAir && p.inventory[22] == second,
                    "right-click does not hide a borrowed social piece");
                shared.favorited = false;
                transfers = achievements = 0;
                Right();
                Require(p.armor[0] == first && p.armor[10] == second && p.inventory[22].IsAir &&
                    transfers == 1 && achievements == 1 && destination == 10 && equipContext == 9 && transferContext == 9,
                    "the original swap completion sees one social transfer and one social equip");
                var third = p.inventory[22] = new Item(first.type);
                Right();
                Require(p.armor[0] == first && p.armor[10] == second && p.inventory[22] == third &&
                    transfers == 1 && achievements == 1, "occupied social slot cannot replace either worn item");
                Left(p.armor, 9, 10); Left(p.inventory, 0, 23);
                Left(p.inventory, 0, 22); Left(p.armor, 9, 10);
                Require(Main.mouseItem.IsAir && p.armor[10] == third && p.inventory[23] == second,
                    "real pickup and drop on the social slot retain both physical items");
                RightSocial();
                Require(p.armor[0] == third && p.armor[10] == first, "native vanity swap still exchanges the two identities");
                Left(p.armor, 8, 0); Left(p.inventory, 0, 22);
                Left(p.inventory, 0, 23); Left(p.armor, 8, 0);
                Require(p.armor[0] == second && p.armor[10] == first && p.inventory[22] == third, "reverse manual placement");
                p.armor[3].SetDefaults(ItemID.WarriorEmblem);
                Require(!ItemSlot.CanEquipInArmorSlot(p, new Item(ItemID.WarriorEmblem), 4), "native accessory duplicate rejection remains");
                p.armor[3].Prefix(PrefixID.Warding);
                p.Loadouts[0].Armor[3].SetDefaults(ItemID.WarriorEmblem);
                p.Loadouts[0].Armor[3].favorited = true;
                p.Loadouts[2].Armor[0].SetDefaults(ItemID.CopperHelmet);
                p.Loadouts[2].Armor[10].SetDefaults(ItemID.CopperHelmet);
                RoundTrip(p);
                Toggle(false);
                p.TrySwitchingLoadout(2);
                Require(p.CurrentLoadoutIndex == 2 && p.Loadouts[1].Armor[0] == second && p.Loadouts[1].Armor[10] == first,
                    "switching away preserves the disabled duplicate on its real loadout");
                p.dead = true; p.DropItems(true); p.dead = false;
                RoundTrip(p);
                p.TrySwitchingLoadout(1);
                RoundTrip(p);
                Require(p.armor[10] == first && p.armor[0] == second, "disabling does not move the duplicate");
                Left(p.armor, 9, 10); Left(p.inventory, 0, 23);
                Require(p.inventory[23] == first && p.armor[10].IsAir && Main.mouseItem.IsAir, "disabled duplicate can still be removed");
                Toggle(true);
                p.armor[0] = new Item();
                var loan = p.Loadouts[0].Armor[0] = new Item(first.type) { favorited = true };
                p.armor[10] = new Item(ItemID.WoodHelmet);
                Right();
                Require(p.GetEffectiveArmor(0) == loan && p.inventory[22] == third && p.armor[0].IsAir,
                    "occupied social slot cannot cause fallback over an effective shared helmet");
                p.armor[10] = new Item();
                Right();
                Require(p.GetEffectiveArmor(0) == loan && p.armor[10] == third && p.inventory[22].IsAir,
                    "real matching loan remains effective after quick equip");
            }
            finally
            {
                audit.UnpatchAll(audit.Id);
                p.dead = wasDead; p.ghost = wasGhost;
                p.armor = armor; p.inventory = inventory; p.Loadouts = groups; p.CurrentLoadoutIndex = index;
                p.dye = dye; p.hideVisibleAccessory = hidden; p.trashItem = trash; Main.clientPlayer = clone;
                p.itemTime = use; p.itemAnimation = animation;
                Main.mouseItem = mouse; Main.cursorOverride = cursor; Main.keyState = key; Main.EquipPageSelected = page;
                Main.mouseLeft = left; Main.mouseLeftRelease = leftUp; Main.mouseRight = right; Main.mouseRightRelease = rightUp;
                Toggle(false);
            }

            void Toggle(bool on)
            {
                NativeQuickItemChecks.Until(() => { Call(owner, "Poll"); return (bool)Call(owner, "CanConfigure", 4); });
                Call(owner, "Set", 4, on);
                NativeQuickItemChecks.Until(() => { Call(owner, "Poll"); return (bool)Call(owner, "IsEnabled", 4) == on; });
            }
            void Left(Item[] items, int kind, int slot)
            { Main.mouseLeft = Main.mouseLeftRelease = true; ItemSlot.LeftClick(items, kind, slot); Main.mouseLeft = false; }
            void Right(bool release = true)
            { Main.mouseRight = true; Main.mouseRightRelease = release; ItemSlot.RightClick(p.inventory, 0, 22); Main.mouseRight = false; }
            void RightSocial()
            { Main.mouseRight = Main.mouseRightRelease = true; ItemSlot.RightClick(p.armor, 9, 10); Main.mouseRight = false; }
        }

        // SerializedClone invokes the native serializer and deserializer,
        // including LoadPlayer_LastMinuteFixes -> FixLoadedData. No save file.
        private static void RoundTrip(Player player)
        {
            var copy = player.SerializedClone();
            Require(copy.CurrentLoadoutIndex == player.CurrentLoadoutIndex, "current loadout survives native serialization");
            Compare(player.armor, copy.armor);
            for (int i = 0; i < player.Loadouts.Length; i++) Compare(player.Loadouts[i].Armor, copy.Loadouts[i].Armor);
            void Compare(Item[] before, Item[] after)
            {
                for (int i = 0; i < before.Length; i++)
                    Require(before[i].type == after[i].type && before[i].stack == after[i].stack &&
                        before[i].prefix == after[i].prefix && before[i].favorited == after[i].favorited,
                        "physical type, count, prefix and favorite at equipment slot " + i);
            }
        }
    }
}
