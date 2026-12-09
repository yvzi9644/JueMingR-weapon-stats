using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionGoalSemanticsChecks
    {
        private static void CheckTradeAccounts(object host, NativeCompanionVerticalFollowChecks.Scenario scene,
            Action<string, Action, Func<string, string>[]> send, Func<CompanionTaskSnapshot> taskView,
            Action<Func<string, string>> continuation)
        {
            if (NPCInteractions.All.Count == 0) NPCInteractions.Initialize();
            Player body = scene.Body;
            var beforeNpcs = Main.npc.Skip(17).Take(4).ToArray();
            NPC Spawn(int slot, int id, int dx)
            {
                var vendor = Main.npc[slot] = new NPC();
                vendor.SetDefaults(id);
                vendor.whoAmI = slot;
                vendor.active = true;
                vendor.Center = body.Center + new Vector2(dx, 0);
                return vendor;
            }
            var merchant = Spawn(17, NPCID.Merchant, 24);
            var dealer = Spawn(18, NPCID.ArmsDealer, -24);
            var goblin = Spawn(19, NPCID.GoblinTinkerer, 36);
            var nurse = Spawn(20, NPCID.Nurse, -38);
            body.inventory[10] = new Item(ItemID.Torch) { stack = 12 };
            body.inventory[20] = new Item(ItemID.CopperShortsword);
            body.inventory[21] = new Item(ItemID.CopperBroadsword);
            body.inventory[53] = new Item(ItemID.GoldCoin) { stack = 3 };
            int Stock(int type) => body.inventory.Where(item => item.type == type).Sum(item => item.stack);
            int Cash() => Stock(ItemID.CopperCoin) + 100 * Stock(ItemID.SilverCoin) + 10000 * Stock(ItemID.GoldCoin);
            string torch = Lang.GetItemNameValue(ItemID.Torch);
            const string torchAction = "买2个火把";
            const string potionAction = "买1瓶弱效治疗药水";
            const string torchOrder = torchAction + "，这笔最多2银币";
            const string potionOrder = "再" + potionAction + "，这笔最多10银币";
            var aliases = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.ItemBrowser.NativeItemAliases")
                .GetMethod("IsPending", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            NativeQuickItemChecks.Until(() => !(bool)aliases.Invoke(null, new object[] { "火把" }));
            var ledger = (System.Collections.IDictionary)Get(host, "taskLedger");
            CompanionTaskSnapshot Wait()
            {
                for (int tick = 0; tick < 230 && taskView()?.IsActive == true; tick++) scene.StepOwner(Vector2.Zero);
                return taskView();
            }
            object Observe(string id, NPC target) => Use(id, "find_game", Fields(("kind", "observe"),
                ("operation", "observe_npcs"), ("arguments", Fields(("filter", target.FullName)))));
            string Reference(string wire, string id)
            {
                var match = Regex.Match(ToolReceipt(wire, id), @"npc:[^\s；。]+");
                Require(match.Success, "the actual NPC is observed: " + ToolReceipt(wire, id));
                return match.Value;
            }
            object QueryQuote(string id, int type, string npc) => Use(id, "find_game", Fields(("kind", "observe"),
                ("operation", "shop_quote"), ("arguments", Fields(("item_type", type), ("npc", npc)))));
            int UnitPrice(string wire, string id)
            {
                var match = Regex.Match(ToolReceipt(wire, id), @"单价\s*([0-9]+)");
                Require(match.Success, "the native quote is available: " + ToolReceipt(wire, id));
                return Int32.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            string Seal(string raw, params object[] effects) => Turn(Use("accounts-seal", "interpret_player_request",
                Fields(("act", "commission"), ("evidence", raw), ("effects", effects))));
            object Grant(string operation, string words, Dictionary<string, object> args) =>
                Fields(("effect", operation), ("evidence", words), ("scope", args));
            Dictionary<string, object> Buy(int type, int quantity, int limit) =>
                Fields(("item_type", type), ("amount", quantity), ("budget_copper", limit));
            object Step(string op, Dictionary<string, object> args, string npc) =>
                Fields(("operation", op), ("arguments", Fields(args.Select(row => (row.Key, row.Value)).Append(("npc", (object)npc)).ToArray())));
            object Submit(string id, params object[] steps) => Use(id, "start_local_task", Fields(("steps", steps)));
            object Stage(string key, object step) => Fields(("id", key), ("steps", new[] { step }));
            void CheckReceipt(string wire, string id, bool accepted)
            {
                string receipt = ToolReceipt(wire, id);
                Require(receipt.Contains(accepted ? "accepted" : "rejected"), id + ": " + receipt);
            }
            void RejectOrder(string raw, int torchLimit)
            {
                int money = Cash(), lights = Stock(ItemID.Torch), medicines = Stock(ItemID.LesserHealingPotion), jobs = ledger.Count;
                string receipt = null;
                var first = Buy(ItemID.Torch, 2, torchLimit);
                var second = Buy(ItemID.LesserHealingPotion, 1, 1000);
                send(raw, null, new Func<string, string>[]
                {
                    _ => Seal(raw, Grant("buy_item", torchAction, first), Grant("buy_item", potionAction, second)),
                    _ => Turn(Observe("accounts-merchant", merchant)),
                    wire => Turn(Submit("accounts-rejected", Step("buy_item", first, Reference(wire, "accounts-merchant")),
                        Step("buy_item", second, Reference(wire, "accounts-merchant")))),
                    wire => { receipt = ToolReceipt(wire, "accounts-rejected"); return Text("遵守原预算。"); }
                });
                Wait();
                Console.WriteLine($"ORDER CAP {raw} money={money - Cash()} torch={Stock(ItemID.Torch) - lights} potion={Stock(ItemID.LesserHealingPotion) - medicines} jobs={ledger.Count - jobs} {receipt}");
                Require(receipt?.Contains("rejected") == true && ledger.Count == jobs && Cash() == money && Stock(ItemID.Torch) == lights &&
                    Stock(ItemID.LesserHealingPotion) == medicines, "over-budget purchase never changes wallet, inventory or task ledger");
            }
            try
            {
                CheckOwnerPlacement();
                string order = torchOrder + "；" + potionOrder;
                RejectOrder(order, 300);
                RejectOrder(torchOrder + "；" + potionOrder + "，整单最多1铜币。", 200);
                RejectOrder(torchOrder + "；" + potionOrder + "，整单不能超过1铜币。", 200);
                RejectOrder(torchOrder + "；" + potionOrder + "，整单花费不能超过1铜币。", 200);
                RejectOrder(torchOrder + "；" + potionOrder + "，两笔合计花费不能超过1铜币。", 200);
                RejectOrder(torchOrder + "；" + potionAction + "，这笔不能超过1铜币。", 200);
                RejectOrder(torchOrder + "；" + potionOrder + "，整单不能超过我写的上限。", 200);
                const string capOnly = "整单最多1铜币。";
                int beforeCapJobs = ledger.Count;
                send(capOnly, null, new Func<string, string>[]
                {
                    _ => Seal(capOnly, Grant("stand_by", capOnly, Fields())),
                    wire =>
                    {
                        Require(ToolReceipt(wire, "accounts-seal").Contains("这项效果须来自本条真实委托"),
                            "an explicit spending limit supplies no action");
                        return Text("收到整单上限。");
                    }
                });
                Require(ledger.Count == beforeCapJobs, "a monetary limit alone never starts an action");
                int initialCash = Cash(), initialTorch = Stock(ItemID.Torch), initialPotion = Stock(ItemID.LesserHealingPotion);
                var torchArgs = Buy(ItemID.Torch, 2, 200);
                var potionArgs = Buy(ItemID.LesserHealingPotion, 1, 1000);
                string shop = null;
                int torchPrice = 0, potionPrice = 0, background = 0;
                object potionStep = null;
                order += "，整单不能超过5银币。";
                send(order, null, new Func<string, string>[]
                {
                    _ => Seal(order, Grant("buy_item", torchAction, torchArgs), Grant("buy_item", potionAction, potionArgs)),
                    _ => Turn(Observe("accounts-observed", merchant)),
                    wire =>
                    {
                        shop = Reference(wire, "accounts-observed");
                        return Turn(QueryQuote("quote-torch", ItemID.Torch, shop), QueryQuote("quote-heal", ItemID.LesserHealingPotion, shop));
                    },
                    wire =>
                    {
                        torchPrice = UnitPrice(wire, "quote-torch");
                        potionPrice = UnitPrice(wire, "quote-heal");
                        Require(2 * torchPrice + potionPrice > 1 && 2 * torchPrice + potionPrice <= 500,
                            "actual native prices fit within 500 copper even though the two permission ceilings add to 1200");
                        var torchStep = Step("buy_item", torchArgs, shop);
                        potionStep = Step("buy_item", potionArgs, shop);
                        return Turn(Use("accounts-register", "interpret_goal", Fields(("intent", "plan"), ("subject", "两笔分别报价"),
                            ("requirements", new[] { Stage("torch", torchStep), Stage("medicine", potionStep) }))),
                            Submit("accounts-first", torchStep), Submit("accounts-repeat", torchStep));
                    },
                    wire =>
                    {
                        CheckReceipt(wire, "accounts-first", true);
                        CheckReceipt(wire, "accounts-repeat", true);
                        var first = Regex.Match(ToolReceipt(wire, "accounts-first"), @"[a-f0-9]{32}");
                        Require(first.Success && ToolReceipt(wire, "accounts-repeat").Contains(first.Value),
                            "resent model tool reads the same admission, without another native job");
                        return Text("等待实际原版购买。");
                    }
                });
                var firstBuy = taskView();
                continuation(wire =>
                {
                    if (Interlocked.Increment(ref background) == 1)
                        return Turn(Submit("accounts-second", potionStep), Submit("accounts-second-repeat", potionStep));
                    CheckReceipt(wire, "accounts-second", true);
                    return Text("已按第二笔原版回执购买。");
                });
                for (int i = 0; i < 480 && (taskView().TaskId == firstBuy.TaskId || taskView().IsActive); i++)
                {
                    scene.StepOwner(Vector2.Zero);
                    Call(host, "PumpChat");
                    if (i % 6 == 0) Thread.Sleep(1);
                }
                var later = taskView();
                var profile = (CompanionProfile)Get(scene.Actor, "Profile");
                var settledFirst = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, firstBuy.TaskId);
                Require(later.GoalId == firstBuy.GoalId && later.TaskId != firstBuy.TaskId && later.State == "succeeded" &&
                    settledFirst.Attempts.Single().Completed == 2 && later.Attempts.Single().Completed == 1 &&
                    Stock(ItemID.Torch) == initialTorch + 2 && Stock(ItemID.LesserHealingPotion) == initialPotion + 1 &&
                    initialCash - Cash() == 2 * torchPrice + potionPrice,
                    "two exact native quotes and independent staged budgets purchase only the requested stock: " + later.Detail);
                Console.WriteLine($"PASS two native debits total {initialCash - Cash()} copper under the 500-copper order cap despite 1200 copper of individual ceilings; staged receipt replay unchanged.");
                continuation(null);
                CheckChangingQuote();

                string sellOne = "卖1个" + torch + "给商人";
                string sellTwo = "把" + torch + "卖掉2个给军火商";
                string sales = sellOne + "，" + sellTwo + "。";
                var one = Fields(("item_type", (int)ItemID.Torch), ("amount", 1));
                var two = Fields(("item_type", (int)ItemID.Torch), ("amount", 2));
                int beforeSale = Stock(ItemID.Torch), beforePayout = Cash();
                send(sales, null, new Func<string, string>[]
                {
                    _ => Seal(sales, Grant("sell_item", sellOne, one), Grant("sell_item", sellTwo, two)),
                    _ => Turn(Observe("sale-to-merchant", merchant), Observe("sale-to-dealer", dealer)),
                    wire =>
                    {
                        one["npc"] = Reference(wire, "sale-to-merchant");
                        two["npc"] = Reference(wire, "sale-to-dealer");
                        return Turn(Submit("sell-both", Fields(("operation", "sell_item"), ("each", new[] { one, two }))));
                    },
                    wire => { CheckReceipt(wire, "sell-both", true); return Text("按两笔回执。"); }
                });
                var salesJob = taskView();
                for (int tick = 0; tick < 170 && Stock(ItemID.Torch) == beforeSale; tick++) scene.StepOwner(Vector2.Zero);
                int betweenPayout = Cash();
                Require(Stock(ItemID.Torch) == beforeSale - 1 && betweenPayout > beforePayout,
                    "the first Each iteration completes a cash sale to the actual Merchant");
                var originalSalesJob = ledger[salesJob.TaskId];
                dealer.active = false;
                for (int tick = 0; tick < 90 && (bool)Get(originalSalesJob, "Active"); tick++) scene.StepOwner(Vector2.Zero);
                Require((string)Get(originalSalesJob, "State") == "failed" && Stock(ItemID.Torch) == beforeSale - 1 && Cash() == betweenPayout,
                    "the second vendor is gone before the next Each sale can move inventory: " + Get(originalSalesJob, "Detail"));
                dealer.active = true;
                const string walk = "那这段走路过去，剩下照旧。";
                send(walk, null, new Func<string, string>[]
                {
                    _ => Turn(Use("sales-walk-meaning", "interpret_player_request",
                        Fields(("act", "revise"), ("evidence", walk), ("travel", "walk")))),
                    _ => Turn(Use("sales-walk", "revise_goal_travel",
                        Fields(("goal_id", salesJob.GoalId.ToString("N")), ("mode", "walk")))),
                    wire =>
                    {
                        Require(ToolReceipt(wire, "sales-walk").Contains("已受理"),
                            "the ordinary exact-goal travel revise restarts the exhausted Each: " + ToolReceipt(wire, "sales-walk"));
                        return Text("只续原来未售的两支。");
                    }
                });
                for (int tick = 0; tick < 450 && (taskView().TaskId == salesJob.TaskId || taskView().IsActive); tick++)
                {
                    scene.StepOwner(Vector2.Zero);
                    Call(host, "PumpChat");
                    if (tick % 6 == 0) Thread.Sleep(1);
                }
                var sold = taskView();
                var oldSales = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, salesJob.TaskId);
                Require(sold.GoalId == salesJob.GoalId && sold.TaskId != salesJob.TaskId && sold.State == "succeeded" &&
                    oldSales.Attempts[0].Completed == 1 && sold.Attempts.Single().Completed == 2 &&
                    Stock(ItemID.Torch) == beforeSale - 3 && Cash() > betweenPayout, "two actual vendors purchase only 1+2: " + sold.Detail);
                var nativeJob = ledger[sold.TaskId];
                var bound = (int?[][])Get(nativeJob, "AccountingEffects");
                var chat = ((System.Collections.IDictionary)Get(host, "chats"))[(profile.OwnerId, profile.Id)];
                var effects = ((System.Collections.IEnumerable)Get(Get(Get(chat, "Goal"), "PlayerPermission"), "Effects")).Cast<object>();
                Require(bound[0][0].HasValue && Get(effects.ElementAt(bound[0][0].Value), "Source").Equals(sellTwo),
                    "the resumed original Each suffix retains the second authored effect's account");
                Console.WriteLine("PASS actual first Each sale, second NPC absent, then explicit same-goal walk revision debits only its own two and keeps its account.");
                continuation(null);

                const string reforge = "重铸铜短剑一次，预算1金币。";
                void Reforge(int type, int attempts, int slot, bool admitted)
                {
                    var args = Fields(("item_type", type), ("attempts", attempts), ("slot", slot), ("budget_copper", 10000));
                    send(reforge, null, new Func<string, string>[]
                    {
                        _ => Seal(reforge, Grant("reforge_item", reforge, args)),
                        _ => Turn(Observe("reforge-goblin", goblin)),
                        wire => Turn(Submit("reforge-one", Step("reforge_item", args, Reference(wire, "reforge-goblin")))),
                        wire => { CheckReceipt(wire, "reforge-one", admitted); return Text("按原版重铸回执。"); }
                    });
                }
                int cashBeforeRoll = Cash(), jobsBeforeRoll = ledger.Count;
                Reforge(ItemID.CopperBroadsword, 1, 21, false);
                Reforge(ItemID.CopperShortsword, 2, 20, false);
                for (int i = 0; i < 12; i++) scene.StepOwner(Vector2.Zero);
                Require(Cash() == cashBeforeRoll && ledger.Count == jobsBeforeRoll && body.inventory[20].prefix == 0 &&
                    body.inventory[21].prefix == 0, "wrong item/roll count cannot reforge or spend a real copper");
                Reforge(ItemID.CopperShortsword, 1, 20, true);
                var rolled = Wait();
                Require(rolled.State == "succeeded" && rolled.Attempts.Single().Completed == 1 && body.inventory[20].prefix != 0 &&
                    body.inventory[21].prefix == 0 && Cash() < cashBeforeRoll && cashBeforeRoll - Cash() <= 10000,
                    "one genuine reforge debits the real wallet and changes only the named original sword: " + rolled.Detail);
                Console.WriteLine("PASS real Goblin reforges only the exact requested Copper Shortsword once.");

                var nurseBehavior = ((CompanionProfile)Get(scene.Actor, "Profile")).Behavior.Clone();
                nurseBehavior.AllowNurse = true;
                nurseBehavior.HealthRecoveryEnabled = false;
                Require((bool)Call(host, "SetBehavior", profile.Id, nurseBehavior), "the native companion permits nurse service");
                NativeCompanionSupplyChecks.SetNursePlayerCoins(host, scene.Actor, false);
                const string petition = "另请护士治疗";
                string paidWork = potionAction + "，这笔最多10银币，" + petition;
                void BuyAndTreat(string raw)
                {
                    var purchase = Buy(ItemID.LesserHealingPotion, 1, 800);
                    var heal = Fields();
                    send(raw, null, new Func<string, string>[]
                    {
                        _ => Seal(raw, Grant("buy_item", potionAction, purchase), Grant("nurse_heal", petition, heal)),
                        _ => Turn(Observe("purchase-witness", merchant), Observe("nurse-witness", nurse)),
                        wire => Turn(Submit("combine-wallet", Step("buy_item", purchase, Reference(wire, "purchase-witness")),
                            Step("nurse_heal", heal, Reference(wire, "nurse-witness")))),
                        wire => { CheckReceipt(wire, "combine-wallet", true); return Text("按原版回执结算。"); }
                    });
                }
                void FinishPurchase(int oldStock)
                {
                    var treatmentJob = ledger[taskView().TaskId];
                    for (int tick = 0; tick < 230 && (int)Get(treatmentJob, "Cursor") == 0 && taskView().IsActive; tick++)
                        scene.StepOwner(Vector2.Zero);
                    Require(taskView().IsActive && (int)Get(treatmentJob, "Cursor") == 1 &&
                        Stock(ItemID.LesserHealingPotion) == oldStock + 1, "the real purchase settles before the referral");
                }
                void FinishNurse()
                {
                    for (int tick = 0; tick < 30 && taskView().IsActive; tick++)
                    {
                        NativeQuickItemChecks.BeginWorldStep();
                        Call(host, "PumpTask", scene.Actor);
                    }
                }

                int priorWallet = Cash(), priorPotions = Stock(ItemID.LesserHealingPotion);
                long priorOwnerWallet = NativeRecoveryServiceChecks.Total(Main.LocalPlayer);
                int fullLife = body.statLifeMax2, injuredLife = Math.Max(1, fullLife - 36);
                body.statLife = injuredLife;
                nurse.Center = body.Center + new Vector2(-24, 0);
                int priorJobs = ledger.Count;
                const string knownCap = "去找护士治疗，整单最多1铜币。";
                send(knownCap, null, new Func<string, string>[]
                {
                    _ => Seal(knownCap, Grant("nurse_heal", "去找护士治疗", Fields())),
                    _ => Turn(Observe("capped-nurse", nurse)),
                    wire => Turn(Submit("capped-quote", Step("nurse_heal", Fields(), Reference(wire, "capped-nurse")))),
                    wire =>
                    {
                        CheckReceipt(wire, "capped-quote", false);
                        Require(ToolReceipt(wire, "capped-quote").Contains("按当前原版报价"), "the rejected visit had a live native quote");
                        return Text("当前报价超过整单预算。");
                    }
                });
                Require(ledger.Count == priorJobs && Call(host, "TryCompanionNurse", scene.Actor).ToString() == "NotRun" &&
                    Cash() == priorWallet && body.statLife == injuredLife && Equals(Call(host, "NursePlayerCoins", profile.Id), false),
                    "a known full quote respects the order cap without an automatic debit or a new owner permission");
                body.statLife--;
                Require(Call(host, "TryCompanionNurse", scene.Actor).ToString() == "Treated" && body.statLife == fullLife && Cash() < priorWallet,
                    "new damage is not frozen by a refused encounter's authorization");
                priorWallet = Cash();

                body.statLife = fullLife; // No payable nurse quote at admission.
                NativeCompanionSupplyChecks.SetNursePlayerCoins(host, scene.Actor, true);
                BuyAndTreat(paidWork + "，整单最多" + potionPrice + "铜币。");
                FinishPurchase(priorPotions);
                Require(priorWallet - Cash() == potionPrice, "the first real purchase uses the whole explicit allowance");
                body.statLife = injuredLife;
                Require(Call(host, "TryCompanionNurse", scene.Actor).ToString() == "NotRun" && body.statLife == injuredLife,
                    "automatic care cannot pay on behalf of the active capped nurse step");
                FinishNurse();
                var overOrder = taskView();
                Require(overOrder.State == "failed" && overOrder.Attempts.Count == 2 &&
                    !overOrder.Attempts[1].Issued && overOrder.Attempts[1].CopperSpent == 0 &&
                    overOrder.Attempts[1].Detail.Contains("超过整单剩余预算") && body.statLife == injuredLife,
                    "late native quote checks the balance after the earlier purchase even with a writable owner wallet");
                for (int tick = 0; tick < 31; tick++) NativeQuickItemChecks.BeginWorldStep();
                Require(Call(host, "TryCompanionNurse", scene.Actor).ToString() == "NotRun" &&
                    Cash() == priorWallet - potionPrice && NativeRecoveryServiceChecks.Total(Main.LocalPlayer) == priorOwnerWallet,
                    "retiring the over-budget task does not reissue the same debit through automatic care");
                NativeCompanionSupplyChecks.SetNursePlayerCoins(host, scene.Actor, false);

                body.statLife = fullLife;
                Call(host, "TryCompanionNurse", scene.Actor); // Recovery retires this visit's denial.
                priorWallet = Cash(); priorPotions = Stock(ItemID.LesserHealingPotion);
                BuyAndTreat(paidWork + "。");
                FinishPurchase(priorPotions);
                body.statLife = injuredLife;
                FinishNurse();
                var treated = taskView();
                Require(treated.State == "succeeded" && treated.Attempts.Count == 2 && treated.Attempts[1].Operation == "nurse_heal" &&
                    treated.Attempts[1].Completed == 1 && treated.Attempts[1].CopperSpent > 1 &&
                    Stock(ItemID.LesserHealingPotion) == priorPotions + 1 &&
                    priorWallet - Cash() == treated.Attempts.Sum(attempt => attempt.CopperSpent) &&
                    NativeRecoveryServiceChecks.Total(Main.LocalPlayer) == priorOwnerWallet && body.statLife == fullLife,
                    $"the actual Nurse heals for its full native quote without a separate budget: {treated.Detail}; " +
                    $"wallet={priorWallet - Cash()}, life={body.statLife}/{body.statLifeMax2}; " +
                    String.Join(" | ", treated.Attempts.Select(attempt => attempt.Detail)));
                Console.WriteLine("PASS original shop limit and order cap remain; one real nurse payment without a per-visit cap heals in full.");
            }
            finally
            {
                continuation(null);
                Array.Copy(beforeNpcs, 0, Main.npc, 17, beforeNpcs.Length);
            }

            void CheckOwnerPlacement()
            {
                Player owner = Main.LocalPlayer;
                const int slot = 46;
                var oldItem = owner.inventory[slot];
                var feet = body.Bottom.ToTileCoordinates();
                int x = feet.X + 2, y = feet.Y - 1;
                var oldTile = Main.tile[x, y];
                var nearbyVendors = new[] { merchant, dealer, goblin, nurse };
                try
                {
                    // The trade fixture spawns vendors beside this cell. The
                    // original solid-block placement rejects an occupied cell.
                    foreach (var vendor in nearbyVendors) vendor.active = false;
                    owner.inventory[slot] = new Item(ItemID.StoneBlock) { stack = 3 };
                    Main.tile[x, y] = new Tile();
                    int before = Stock(ItemID.StoneBlock);
                    const string takeWords = "从我的背包拿一块石块";
                    const string placeWords = "放在刚看到的空格";
                    const string raw = takeWords + "，" + placeWords + "。";
                    var take = Fields(("item_type", (int)ItemID.StoneBlock), ("amount", 1), ("source", "owner_inventory"),
                        ("destination", "self_inventory"));
                    object Take() => Fields(("operation", "transfer_item"), ("arguments", take));
                    string RealTarget(string receipt)
                    {
                        string row = receipt.Split('；').FirstOrDefault(part => part.Contains($"({x},{y})"));
                        Require(row != null && row.LastIndexOf("· ", StringComparison.Ordinal) >= 0,
                            "owner commission sees the actual empty tile: " + receipt);
                        return row.Substring(row.LastIndexOf("· ", StringComparison.Ordinal) + 2).Split(' ')[0];
                    }
                    foreach (var (first, second, allowed) in new[]
                    {
                        (takeWords, takeWords, false), (takeWords, placeWords, false), (placeWords, (string)null, false), (takeWords, null, true)
                    })
                    {
                        int jobs = ledger.Count;
                        string receipt = null;
                        var grants = new List<object> { Grant("transfer_item", first, take) };
                        if (second != null) grants.Add(Grant("transfer_item", second, take));
                        grants.Add(Grant("world_use", placeWords, Fields(("action", "place_tile"), ("item_type", (int)ItemID.StoneBlock))));
                        send(raw, null, new Func<string, string>[]
                        {
                            _ => Seal(raw, grants.ToArray()),
                            _ => Turn(Use("actual-empty", "find_game", Fields(("kind", "observe"), ("operation", "observe_tiles"),
                                ("arguments", Fields(("around", "here"), ("radius", 3), ("empty", true), ("offset", 19)))))),
                            wire =>
                            {
                                var place = Fields(("operation", "world_use"), ("arguments", Fields(("action", "place_tile"),
                                    ("item_type", (int)ItemID.StoneBlock), ("target", RealTarget(ToolReceipt(wire, "actual-empty"))))));
                                return Turn(second != null ? Submit("take-and-place", Take(), Take(), place) : Submit("take-and-place", Take(), place));
                            },
                            wire => { receipt = ToolReceipt(wire, "take-and-place"); return Text("遵守原数量。"); }
                        });
                        var settled = Wait();
                        Console.WriteLine($"OWNER TAKE first={first} second={second} owner={owner.inventory[slot].stack} " +
                            $"companion={Stock(ItemID.StoneBlock) - before} tile={Main.tile[x, y].active()} jobs={ledger.Count - jobs} {receipt}");
                        Require(!allowed ? receipt?.Contains("rejected") == true && owner.inventory[slot].stack == 3 &&
                            !Main.tile[x, y].active() && ledger.Count == jobs : receipt?.Contains("accepted") == true &&
                            owner.inventory[slot].stack == 2 && Main.tile[x, y].active() && Main.tile[x, y].type == TileID.Stone &&
                            settled.State == "succeeded" && settled.Attempts.Count == 2 && ledger.Count == jobs + 1,
                            "the single player-authored owner take cannot be multiplied by a second effect on the placement clause: " + settled?.Detail);
                        Require(Stock(ItemID.StoneBlock) == before, "only a single actual item is taken and placed");
                    }
                    Console.WriteLine("PASS false dual owner transfer leaves three stones and an empty tile; actual one-stone transfer and placement succeed.");
                }
                finally
                {
                    foreach (var vendor in nearbyVendors) vendor.active = true;
                    owner.inventory[slot] = oldItem;
                    Main.tile[x, y] = oldTile;
                }
            }

            void CheckChangingQuote()
            {
                int NativeUnit(int type)
                {
                    var quote = new object[] { scene.Actor, merchant, type, 0L };
                    Require(Call(host, "ReadShopQuote", quote) == null && (long)quote[3] > 0, "live vendor has a priced native offer");
                    return (int)(long)quote[3];
                }
                bool homeless = merchant.homeless, charmed = merchant.loveStruck;
                int homeX = merchant.homeTileX, homeY = merchant.homeTileY;
                try
                {
                    // Native shop happiness changes when this resident's
                    // actual discount expires. No shop-price method is mocked.
                    merchant.homeless = false;
                    var home = merchant.Bottom.ToTileCoordinates();
                    merchant.homeTileX = home.X;
                    merchant.homeTileY = home.Y;
                    merchant.loveStruck = true;
                    int cheapTorch = NativeUnit(ItemID.Torch), cheapPotion = NativeUnit(ItemID.LesserHealingPotion);
                    int total = 2 * cheapTorch + cheapPotion;
                    int beforeCash = Cash(), beforeTorch = Stock(ItemID.Torch), beforePotion = Stock(ItemID.LesserHealingPotion);
                    string raw = "预算2银币" + torchAction + "；" + potionOrder + $"，整单不能超过{total}铜币。";
                    var torches = Buy(ItemID.Torch, 2, 200);
                    var potion = Buy(ItemID.LesserHealingPotion, 1, 1000);
                    object laterStep = null;
                    send(raw, null, new Func<string, string>[]
                    {
                        _ => Seal(raw, Grant("buy_item", torchAction, torches), Grant("buy_item", potionAction, potion)),
                        _ => Turn(Observe("changing-vendor", merchant)),
                        wire =>
                        {
                            string target = Reference(wire, "changing-vendor");
                            var firstStep = Step("buy_item", torches, target);
                            laterStep = Step("buy_item", potion, target);
                            return Turn(Use("changing-registration", "interpret_goal", Fields(("intent", "plan"), ("subject", "按现价分两笔"),
                                ("requirements", new[] { Stage("first", firstStep), Stage("second", laterStep) }))),
                                Submit("changing-first", firstStep));
                        },
                        wire => { CheckReceipt(wire, "changing-first", true); return Text("先买火把。"); }
                    });
                    var first = taskView();
                    int background = 0;
                    continuation(wire =>
                    {
                        if (Interlocked.Increment(ref background) == 1) return Turn(Submit("changing-second", laterStep));
                        CheckReceipt(wire, "changing-second", true);
                        return Text("等待按余款再次核报价。");
                    });
                    for (int tick = 0; tick < 40 && taskView().TaskId == first.TaskId && taskView().IsActive; tick++)
                    {
                        NativeQuickItemChecks.BeginWorldStep();
                        Call(host, "PumpTask", scene.Actor);
                    }
                    var patient = (CompanionProfile)Get(scene.Actor, "Profile");
                    var settledFirst = (CompanionTaskSnapshot)Call(host, "GetTask", patient.OwnerId, patient.Id, first.TaskId);
                    Require(settledFirst.State == "succeeded" &&
                        settledFirst.Attempts.Single().CopperSpent == 2L * cheapTorch && beforeCash - Cash() == 2 * cheapTorch &&
                        Stock(ItemID.Torch) == beforeTorch + 2 && Stock(ItemID.LesserHealingPotion) == beforePotion,
                        $"original first payment state={settledFirst.State} receipt={settledFirst.Attempts.LastOrDefault()?.CopperSpent} " +
                        $"expected={2 * cheapTorch} wallet={beforeCash - Cash()} torch={Stock(ItemID.Torch) - beforeTorch} " +
                        $"potion={Stock(ItemID.LesserHealingPotion) - beforePotion} current={taskView().State}; {settledFirst.Detail}");
                    NativeQuickItemChecks.Until(() =>
                    {
                        Call(host, "PumpChat");
                        return taskView().TaskId != first.TaskId && Volatile.Read(ref background) > 1;
                    });
                    var next = taskView();
                    Require(next.GoalId == first.GoalId && next.IsActive, "second transaction is admitted at the still-affordable original quote");
                    merchant.loveStruck = false;
                    int dearerPotion = NativeUnit(ItemID.LesserHealingPotion);
                    Require(dearerPotion > cheapPotion && dearerPotion < total, "new native quote fits the original order but exceeds its actual remainder");
                    var failed = Wait();
                    Require(failed.TaskId == next.TaskId && failed.State == "failed" && beforeCash - Cash() == 2 * cheapTorch &&
                        Stock(ItemID.LesserHealingPotion) == beforePotion, "expired original discount never charges above the remaining order cap: " + failed.Detail);
                    Console.WriteLine($"PASS after {2 * cheapTorch} real copper settled, the second native quote rose from {cheapPotion} to {dearerPotion}; wallet and item unchanged.");
                }
                finally
                {
                    continuation(null);
                    merchant.homeless = homeless;
                    merchant.loveStruck = charmed;
                    merchant.homeTileX = homeX;
                    merchant.homeTileY = homeY;
                }
            }
        }

        private static void CheckTradeLanguage(object host, CompanionProfile profile,
            NativeCompanionVerticalFollowChecks.Scenario scene, Action<string, Action, Func<string, string>[]> send,
            Func<CompanionTaskSnapshot> taskView)
        {
            if (NPCInteractions.All.Count == 0) NPCInteractions.Initialize();
            const int slot = 17;
            Player body = scene.Body;
            var old = Main.npc[slot];
            var vendor = new NPC();
            vendor.SetDefaults(NPCID.Merchant);
            vendor.whoAmI = slot;
            vendor.active = true;
            vendor.Center = body.Center + new Vector2(28f, 0f);
            Main.npc[slot] = vendor;
            try
            {
                body.inventory[10] = new Item(ItemID.Torch) { stack = 104 };
                body.inventory[11] = new Item(ItemID.SiltBlock) { stack = 2 };
                body.inventory[52] = new Item(ItemID.SilverCoin) { stack = 10 };
                int Stock(int type) => body.inventory.Where(item => item.type == type).Sum(item => item.stack);
                int Cash() => Stock(ItemID.CopperCoin) + 100 * Stock(ItemID.SilverCoin) + 10000 * Stock(ItemID.GoldCoin);
                int ledgerCount = ((System.Collections.IDictionary)Get(host, "taskLedger")).Count;
                int cash = Cash();
                string Witness(string wire, string call)
                {
                    string receipt = ToolReceipt(wire, call);
                    var reference = System.Text.RegularExpressions.Regex.Match(receipt, @"npc:[^\s；。]+");
                    Require(reference.Success, "native observation resolves the present Merchant: " + receipt);
                    return reference.Value;
                }
                void Offer(string raw, string operation, int type, bool accepted, int units = 2, string effectWords = null,
                    int budget = 100, bool requiresWood = false)
                {
                    var scope = Fields(("item_type", type), ("amount", units));
                    if (operation == "buy_item") scope["budget_copper"] = budget;
                    var effect = Fields(("effect", operation), ("scope", scope));
                    if (effectWords != null) effect["evidence"] = effectWords;
                    Dictionary<string, object> Gate(bool execution)
                    {
                        var gate = Fields(("observation", "has_item"), ("arguments", Fields(("item_type", (int)ItemID.Wood))),
                            ("expected", true), ("wait", true));
                        if (execution) gate["timeout_ticks"] = 600;
                        return gate;
                    }
                    if (requiresWood)
                    {
                        effect["evidence"] = raw;
                        effect["condition"] = Gate(false);
                    }
                    send(raw, null, new Func<string, string>[]
                    {
                        _ => Turn(Use("trade-meaning", "interpret_player_request", Fields(("act", "commission"),
                            ("evidence", raw), ("effects", new[] { effect })))),
                        _ => Turn(Use("trade-vendor", "find_game", Fields(("kind", "observe"), ("operation", "observe_npcs"),
                            ("arguments", Fields(("filter", vendor.FullName)))))),
                        wire =>
                        {
                            var action = scope.ToDictionary(pair => pair.Key, pair => pair.Value);
                            action["npc"] = Witness(wire, "trade-vendor");
                            if (requiresWood)
                                return Turn(Use("trade-submit", "start_local_task", Fields(("steps", new[] {
                                    Fields(("operation", operation), ("arguments", action), ("condition", Gate(true))) }))));
                            return Turn(Use("trade-submit", "start_local_task", Fields(("operation", operation), ("arguments", action))));
                        },
                        wire =>
                        {
                            string receipt = ToolReceipt(wire, "trade-submit");
                            Require(accepted ? receipt.Contains("accepted") : receipt.Contains("rejected"),
                                "actual trade admission matches the authored disposition: " + receipt);
                            return Text("按游戏回执处理。");
                        }
                    });
                }
                Offer("把这两块泥沙块用这台提炼机提炼一下。", "sell_item", ItemID.SiltBlock, accepted: false);
                Offer("这两块泥沙块不要卖，拿去提炼。", "sell_item", ItemID.SiltBlock, accepted: false);
                Offer("这两块泥沙块能卖吗？把它们提炼。", "sell_item", ItemID.SiltBlock, accepted: false);
                Offer("把这两块泥沙块用这台提炼机提炼一下，最多1银币。", "buy_item", ItemID.SiltBlock, accepted: false);
                string torch = Lang.GetItemNameValue(ItemID.Torch);
                Offer("买2个" + torch + "，纸条上写着「预算一银币」。", "buy_item", ItemID.Torch, accepted: false);
                Offer("买2个" + torch + "，纸条上写着预算一银币吗？", "buy_item", ItemID.Torch, accepted: false);
                string exactSale = "卖1个" + torch + "而不是99个" + torch + "给商人。";
                Offer(exactSale, "sell_item", ItemID.Torch, accepted: false, units: 99);
                Offer(exactSale, "sell_item", ItemID.Torch, accepted: false, units: 99, effectWords: "99个" + torch + "给商人");
                Offer("卖1个" + torch + "给商人，纸条上写着『卖99个" + torch + "』。", "sell_item", ItemID.Torch, accepted: false, units: 99);
                for (int tick = 0; tick < 15; tick++) scene.StepOwner(Vector2.Zero);
                Require(((System.Collections.IDictionary)Get(host, "taskLedger")).Count == ledgerCount &&
                    Stock(ItemID.SiltBlock) == 2 && Stock(ItemID.Torch) == 104 && Cash() == cash,
                    "the merchant cannot spend a resource named and counted for extraction, a prohibition or a question");
                Offer(exactSale, "sell_item", ItemID.Torch, accepted: true, units: 1);
                for (int tick = 0; tick < 180 && taskView().IsActive; tick++) scene.StepOwner(Vector2.Zero);
                Require(taskView().State == "succeeded" && Stock(ItemID.Torch) == 103 && Stock(ItemID.SiltBlock) == 2 &&
                    Cash() > cash && taskView().Attempts.Single().Completed == 1,
                    "the actionable sale debits precisely one torch and increases the companion wallet: " + taskView().Detail);
                Offer("这两支" + torch + "给商人换成钱。", "sell_item", ItemID.Torch, accepted: true);
                for (int tick = 0; tick < 180 && taskView().IsActive; tick++) scene.StepOwner(Vector2.Zero);
                Require(taskView().State == "succeeded" && Stock(ItemID.Torch) == 101 &&
                    taskView().Attempts.Single().Completed == 2, "object-first sale stays authorized: " + taskView().Detail);
                int saleCash = Cash();
                Offer("买2个" + torch + "，本次最多2银币。", "buy_item", ItemID.Torch, accepted: true, budget: 200);
                for (int tick = 0; tick < 180 && taskView().IsActive; tick++) scene.StepOwner(Vector2.Zero);
                Require(taskView().State == "succeeded" && Stock(ItemID.Torch) == 103 && Cash() < saleCash &&
                    saleCash - Cash() <= 200 && taskView().Attempts.Single().Completed == 2,
                    "a genuine authored budget buys two original torches inside the real wallet limit: " + taskView().Detail);
                for (int slotIndex = 0; slotIndex < body.inventory.Length; slotIndex++)
                    if (body.inventory[slotIndex].type == ItemID.Wood) body.inventory[slotIndex] = new Item();
                int beforeConditionalBuy = Cash();
                Offer("如果背包里有木头，就买2个" + torch + "预算2银币。", "buy_item", ItemID.Torch,
                    accepted: true, budget: 200, requiresWood: true);
                for (int tick = 0; tick < 14; tick++) scene.StepOwner(Vector2.Zero);
                Require(taskView().IsActive && Stock(ItemID.Torch) == 103 && Cash() == beforeConditionalBuy,
                    "an authentic conditional budget cannot spend the wallet while its Wood observation is false");
                body.inventory[18] = new Item(ItemID.Wood);
                for (int tick = 0; tick < 180 && taskView().IsActive; tick++) scene.StepOwner(Vector2.Zero);
                Require(taskView().State == "succeeded" && Stock(ItemID.Torch) == 105 && Cash() < beforeConditionalBuy &&
                    beforeConditionalBuy - Cash() <= 200 && taskView().Attempts.Single().Completed == 2,
                    "the budget inside the actual conditional action becomes spendable after the original observation: " + taskView().Detail);
                Console.WriteLine("PASS a true purchase uses its explicit budget; quoted or queried limits cannot spend, and a conditional limit waits for wood.");
                Console.WriteLine("PASS a present merchant does not turn extracted Silt into authority to sell or buy it; a real object-first sale pays the companion.");

                void RunDefault(string raw, string operation, Dictionary<string, object> args, bool accepted = true)
                {
                    send(raw, null, new Func<string, string>[]
                    {
                        _ => Turn(Use("default-meaning", "interpret_player_request", Fields(("act", "commission"),
                            ("evidence", raw), ("effects", new[] { Fields(("effect", operation), ("scope", args)) })))),
                        _ => Turn(Use("default-submit", "start_local_task", Fields(("operation", operation), ("arguments", args)))),
                        wire =>
                        {
                            string receipt = ToolReceipt(wire, "default-submit");
                            Require(receipt.Contains(accepted ? "accepted" : "rejected"), "native admission matches the request: " + receipt);
                            return Text("按实际动作处理。");
                        }
                    });
                    if (accepted)
                    {
                        for (int tick = 0; tick < 150 && taskView().IsActive; tick++) scene.StepOwner(Vector2.Zero);
                        Require(taskView().State == "succeeded", "the original default consumer settles: " + taskView().Detail);
                    }
                }

                body.inventory[23] = new Item(ItemID.HerbBag) { stack = 100 };
                string bag = Lang.GetItemNameValue(ItemID.HerbBag);
                string openOnlyOne = "打开1个" + bag + "而不是99个" + bag + "。";
                RunDefault(openOnlyOne, "open_container", Fields(("item_type", (int)ItemID.HerbBag), ("amount", 99)), accepted: false);
                RunDefault("卖1个" + bag + "给商人。", "open_container", Fields(("item_type", (int)ItemID.HerbBag), ("amount", 1)), accepted: false);
                Require(Stock(ItemID.HerbBag) == 100, "contrast amounts or selling directions cannot open native bags");
                RunDefault(openOnlyOne, "open_container", Fields(("item_type", (int)ItemID.HerbBag), ("amount", 1)));
                Require(Stock(ItemID.HerbBag) == 99 && taskView().Attempts.Single().Completed == 1,
                    "the correct open consumes exactly one real bag");
                Console.WriteLine("PASS changing the effect label or using a contrast count cannot open native bags; the authorized one consumes one.");

                var point = body.Bottom.ToTileCoordinates();
                point.Y--;
                Main.sittingManager = new AnchoredEntitiesCollection();
                Terraria.Tile bottom = Main.tile[point.X, point.Y];
                Terraria.Tile top = Main.tile[point.X, point.Y - 1];
                try
                {
                    var bottomChair = new Tile { type = TileID.Chairs, frameX = 18, frameY = 18 };
                    var topChair = new Tile { type = TileID.Chairs, frameX = 18 };
                    bottomChair.active(true);
                    topChair.active(true);
                    Main.tile[point.X, point.Y] = bottomChair;
                    Main.tile[point.X, point.Y - 1] = topChair;
                    body.sitting.SitDown(body, point.X, point.Y);
                    Require(body.sitting.isSitting, "native fixture seats the body on the actual chair");
                    int settledCount = ((System.Collections.IDictionary)Get(host, "taskLedger")).Count;
                    RunDefault("这把椅子给我看看。", "use_furniture", Fields(("action", "stand")), accepted: false);
                    RunDefault("搜索我周围50格的怪。", "clear_area", Fields(("radius", 50)), accepted: false);
                    Require(body.sitting.isSitting && ((System.Collections.IDictionary)Get(host, "taskLedger")).Count == settledCount,
                        "mere inspection never stands the body up or submits a combat task");
                    RunDefault("这把椅子上已经坐够了，现在请站起来。", "use_furniture", Fields(("action", "stand")));
                    Require(!body.sitting.isSitting, "stand releases the real seat without requiring a target");
                }
                finally
                {
                    Main.tile[point.X, point.Y] = bottom;
                    Main.tile[point.X, point.Y - 1] = top;
                }

                var angler = new NPC();
                angler.SetDefaults(NPCID.Angler);
                angler.whoAmI = slot;
                angler.active = true;
                angler.Center = body.Center + new Vector2(28f, 0f);
                Main.npc[slot] = angler;
                Main.anglerQuest = 10;
                Main.anglerQuestFinished = true;
                Main.anglerWhoFinishedToday = new List<string> { Main.LocalPlayer.name };
                body.anglerQuestsFinished = 4;
                int fish = Main.anglerQuestItemNetIDs[Main.anglerQuest];
                body.inventory[22] = new Item(fish) { stack = 2 };
                RunDefault("今天这条任务鱼，替我交给渔夫吧。", "turn_in_angler", Fields());
                Require(Stock(fish) == 1 && body.anglerQuestsFinished == 5 && Main.anglerWhoFinishedToday.Contains(body.name),
                    "the unique nearby Angler accepts the real companion fish without a model-selected NPC");
                Console.WriteLine("PASS furniture stand without a target and real daily fish turn-in to the single eligible Angler.");
            }
            finally { Main.npc[slot] = old; }
        }
    }
}
