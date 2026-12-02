using System;
using System.Linq;
using System.Text.RegularExpressions;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionGoalSemanticsChecks
    {
        private static void CheckTradeTargets(object host, NativeCompanionVerticalFollowChecks.Scenario scene,
            Action<string, Action, Func<string, string>[]> send, Func<CompanionTaskSnapshot> taskView)
        {
            if (NPCInteractions.All.Count == 0) NPCInteractions.Initialize();
            var body = scene.Body;
            var previous = Main.npc.Skip(17).Take(2).ToArray();
            NPC Spawn(int slot, int type, string name, int distance)
            {
                var npc = Main.npc[slot] = new NPC();
                npc.SetDefaults(type);
                npc.whoAmI = slot;
                npc.GivenName = name;
                npc.active = true;
                npc.Center = body.Center + new Vector2(distance, 0);
                return npc;
            }
            var merchant = Spawn(17, NPCID.Merchant, "Roe", 42);
            var arms = Spawn(18, NPCID.ArmsDealer, "Finn", 12);
            body.inventory[20] = new Item(ItemID.Torch) { stack = 20 };
            body.inventory[53] = new Item(ItemID.GoldCoin) { stack = 2 };
            var ledger = (System.Collections.IDictionary)Get(host, "taskLedger");
            var aliases = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.ItemBrowser.NativeItemAliases")
                .GetMethod("IsPending", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            NativeQuickItemChecks.Until(() => !(bool)aliases.Invoke(null, new object[] { "火把" }));
            int Count(int type) => body.inventory.Where(item => item.type == type).Sum(item => item.stack);
            int Cash() => Count(ItemID.CopperCoin) + 100 * Count(ItemID.SilverCoin) + 10000 * Count(ItemID.GoldCoin);
            int Torches() => Count(ItemID.Torch);
            object Observe(string id, NPC npc) => Use(id, "find_game", Fields(("kind", "observe"), ("operation", "observe_npcs"),
                ("arguments", Fields(("filter", npc.FullName)))));
            string Ref(string wire, string id)
            {
                var match = Regex.Match(ToolReceipt(wire, id), @"npc:[^\s；。]+");
                Require(match.Success, "read a current native vendor instance: " + ToolReceipt(wire, id));
                return match.Value;
            }
            object Step(string kind, int amount, string reference = null)
            {
                var args = Fields(("item_type", (int)ItemID.Torch), ("amount", amount));
                if (kind == "buy_item") args.Add("budget_copper", 10000);
                if (reference != null) args.Add("npc", reference);
                return Fields(("operation", kind), ("arguments", args));
            }
            object Grant(string kind, string quote, int amount)
            {
                var scope = Fields(("item_type", (int)ItemID.Torch), ("amount", amount));
                if (kind == "buy_item") scope.Add("budget_copper", 10000);
                return Fields(("effect", kind), ("evidence", quote), ("scope", scope));
            }
            string Seal(string order, params object[] grants) => Turn(Use("vendor-meaning", "interpret_player_request",
                Fields(("act", "commission"), ("evidence", order), ("effects", grants))));
            string SendSteps(string id, params object[] steps) => Turn(Use(id, "start_local_task", Fields(("steps", steps))));
            void Receipt(string wire, string id, bool accepted)
            {
                string actual = ToolReceipt(wire, id);
                Require(actual.Contains(accepted ? "accepted" : "rejected"), id + ": " + actual);
            }
            CompanionTaskSnapshot Wait()
            {
                for (int tick = 0; tick < 170 && taskView().IsActive; tick++) scene.StepOwner(Vector2.Zero);
                return taskView();
            }
            int Coins(CompanionTaskAttempt receipt, string phrase)
            {
                var amount = Regex.Match(receipt.Detail, phrase + @"\s*(\d+)\s*铜币");
                Require(amount.Success, "receipt from native settlement: " + receipt.Detail);
                return Int32.Parse(amount.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            void CheckSales(int oldStock, int oldCash, params (NPC vendor, int units)[] expected)
            {
                var task = Wait();
                Require(task.State == "succeeded" && task.Attempts.Count == expected.Length, "native sales settled: " + task.Detail);
                int payout = 0;
                for (int i = 0; i < expected.Length; i++)
                {
                    var attempt = task.Attempts[i];
                    Require(attempt.Completed == expected[i].units && attempt.Detail.Contains(expected[i].vendor.FullName),
                        "native sale reached its own seller and quantity: " + attempt.Detail);
                    payout += Coins(attempt, "队友获得");
                }
                Require(Torches() == oldStock - expected.Sum(sale => sale.units) && payout > 0 && Cash() - oldCash == payout,
                    "native payouts balance exactly with actual sold units");
            }

            try
            {
                const string first = "卖1个火把";
                const string second = "把火把卖掉2个";
                const string twoSales = first + "给商人，" + second + "给军火商。";
                string merchantRef = null, armsRef = null;
                int stock = Torches(), coins = Cash(), jobs = ledger.Count;
                // Clip both quotes before the recipient, as a real model can.
                send(twoSales, null, new Func<string, string>[]
                {
                    _ => Seal(twoSales, Grant("sell_item", first, 1), Grant("sell_item", second, 2)),
                    _ => Turn(Observe("vendor-merchant", merchant), Observe("vendor-arms", arms)),
                    wire =>
                    {
                        merchantRef = Ref(wire, "vendor-merchant"); armsRef = Ref(wire, "vendor-arms");
                        return SendSteps("swapped", Step("sell_item", 1, armsRef), Step("sell_item", 2, merchantRef));
                    },
                    wire => { Receipt(wire, "swapped", false); return Text("没有向其他对象交易。"); }
                });
                Require(ledger.Count == jobs && Torches() == stock && Cash() == coins, "swapped live references admit and pay nothing");
                string another = "请" + twoSales;
                send(another, null, new Func<string, string>[]
                {
                    _ => Seal(another, Grant("sell_item", first, 1), Grant("sell_item", second, 2)),
                    _ => SendSteps("reuse-ref", Step("sell_item", 1, merchantRef), Step("sell_item", 2, merchantRef)),
                    wire => { Receipt(wire, "reuse-ref", false); return Text("没有让第一个商人接第二笔。"); }
                });
                Require(ledger.Count == jobs && Torches() == stock && Cash() == coins, "a valid previous reference cannot pay a different effect");
                string correct = "这次" + twoSales;
                send(correct, null, new Func<string, string>[]
                {
                    _ => Seal(correct, Grant("sell_item", first, 1), Grant("sell_item", second, 2)),
                    _ => SendSteps("exact-objects", Step("sell_item", 1, merchantRef), Step("sell_item", 2, armsRef)),
                    wire => { Receipt(wire, "exact-objects", true); return Text("已交给原话两个商人。"); }
                });
                CheckSales(stock, coins, (merchant, 1), (arms, 2));
                stock = Torches(); coins = Cash();
                string omitted = "再" + twoSales;
                send(omitted, null, new Func<string, string>[]
                {
                    _ => Seal(omitted, Grant("sell_item", first, 1), Grant("sell_item", second, 2)),
                    _ => SendSteps("implicit-objects", Step("sell_item", 1), Step("sell_item", 2)),
                    wire => { Receipt(wire, "implicit-objects", true); return Text("按原话核实商人。"); }
                });
                CheckSales(stock, coins, (merchant, 1), (arms, 2));

                const string abbreviated = "这两支火把卖军火商。";
                stock = Torches(); coins = Cash(); jobs = ledger.Count;
                send(abbreviated, null, new Func<string, string>[]
                {
                    _ => Seal(abbreviated, Grant("sell_item", abbreviated, 2)),
                    _ => SendSteps("abbreviated-wrong", Step("sell_item", 2, merchantRef)),
                    wire => { Receipt(wire, "abbreviated-wrong", false); return Text("不能换成普通商人。"); }
                });
                Require(ledger.Count == jobs && Torches() == stock && Cash() == coins, "a naturally omitted recipient preposition does not waive the named class");
                const string abbreviatedAgain = "那两支火把卖军火商。";
                send(abbreviatedAgain, null, new Func<string, string>[]
                {
                    _ => Seal(abbreviatedAgain, Grant("sell_item", abbreviatedAgain, 2)),
                    _ => SendSteps("abbreviated-class", Step("sell_item", 2)),
                    wire => { Receipt(wire, "abbreviated-class", true); return Text("还是交给军火商。"); }
                });
                CheckSales(stock, coins, (arms, 2));

                const string namedPurchase = "从Roe那里买1个火把，这笔最多1金币。";
                stock = Torches(); coins = Cash();
                send(namedPurchase, null, new Func<string, string>[]
                {
                    _ => Seal(namedPurchase, Grant("buy_item", "从Roe那里买1个火把", 1)),
                    _ => SendSteps("buy-by-name", Step("buy_item", 1)),
                    wire => { Receipt(wire, "buy-by-name", true); return Text("到Roe处购买。"); }
                });
                var bought = Wait();
                Require(bought.State == "succeeded" && bought.Attempts.Single().Completed == 1 &&
                    bought.Attempts[0].Detail.Contains(merchant.FullName) && Torches() == stock + 1 &&
                    coins - Cash() == Coins(bought.Attempts[0], "实际支出"), "original named vendor fulfilled the native purchase: " + bought.Detail);

                const string stale = "在附近的军火商那里出售1个火把。";
                stock = Torches(); coins = Cash();
                send(stale, null, new Func<string, string>[]
                {
                    _ => Seal(stale, Grant("sell_item", stale, 1)),
                    _ => SendSteps("old-native-vendor", Step("sell_item", 1, armsRef)),
                    wire => { Receipt(wire, "old-native-vendor", true); return Text("请按指定实例出售。"); }
                });
                arms.active = false;
                var replacement = Spawn(18, NPCID.ArmsDealer, "Chad", 12);
                Require(Wait().State == "failed" && Torches() == stock && Cash() == coins,
                    "a stale witness never sells to the same-slot replacement or another vendor");

                replacement.active = false;
                const string absent = "卖1个火把给附近的军火商。";
                jobs = ledger.Count;
                send(absent, null, new Func<string, string>[]
                {
                    _ => Seal(absent, Grant("sell_item", first, 1)),
                    _ => SendSteps("missing-vendor", Step("sell_item", 1)),
                    wire => { Receipt(wire, "missing-vendor", false); return Text("军火商没有在场。"); }
                });
                Require(ledger.Count == jobs && Torches() == stock && Cash() == coins,
                    "omitting the reference when the named class is absent never picks the nearby ordinary Merchant");
                replacement.active = true;

                const string defaultSale = "卖1个火把。";
                send(defaultSale, null, new Func<string, string>[]
                {
                    _ => Seal(defaultSale, Grant("sell_item", defaultSale, 1)),
                    _ => SendSteps("any-vendor", Step("sell_item", 1)),
                    wire => { Receipt(wire, "any-vendor", true); return Text("由原版可交易对象接单。"); }
                });
                CheckSales(stock, coins, (replacement, 1));
                Console.WriteLine("PASS native named trade per effect: swapped/reused references spend zero, omitted references bind original roles, " +
                    "given-name purchase uses the original vendor, stale and absent targets do not pay, and unnamed sale uses the nearest valid vendor.");
            }
            finally { Array.Copy(previous, 0, Main.npc, 17, previous.Length); }
        }
    }
}
