using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TotS.Items;
using TotS.Mail;
using UnityEngine;
using UnityEngine.UI;

namespace Multiplayer;

/// <summary>Letters players write to each other (A-19): multiplayer_letters and multiplayer_test_letter.</summary>
internal static partial class ControlTools
{
    private static void RegisterLetters(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "letters",
            "Letters players write to each other (A-19): the letter desk's writing page (open, recipient, draft, items picked, note), " +
            "the round's counts (written here, told the host, delivered as host, received, refused, items sent and given back, claimed), " +
            "the reward entry a letter's items borrow, the players this game can write to, every player letter in this game's mailbox " +
            "with its words as typed (box, state, sender, items), and with records: true every record's player letters (the host's " +
            "copy of each client's and away player's mail). Read only.",
            (Func<string, string>)LettersTool,
            "{\"type\": \"object\", \"properties\": {\"records\": {\"type\": \"boolean\", \"description\": \"Also list every record's player letters.\"}}}",
            readOnly: true);

        Add(addTool, "test_letter",
            "TEST AID (A-19). action 'send': write and send a letter as the writing page does (to: a player's name or user ID; text; " +
            "items: [{item, count}] from the backpack, item matched on the item's name or type name). 'desk': open the letter desk's " +
            "screen as the desk's Use does. 'open': open the writing page over the open desk screen. 'press': press a part of the open " +
            "page (part: to, write, attach, done, more, row (with row: the item's index in the backpack's kinds), send, cancel, back). " +
            "'icon': the sprite (name) shown as a player letter's sender portrait in the mailbox list; 'sprites': list loaded sprites " +
            "whose name contains filter. Answers the letters report.",
            (Func<string, string>)TestLetterTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"action\": {\"type\": \"string\", \"enum\": [\"send\", \"desk\", \"open\", \"press\", \"icon\", \"sprites\"]}, " +
            "\"to\": {\"type\": \"string\"}, \"text\": {\"type\": \"string\"}, " +
            "\"items\": {\"type\": \"array\", \"items\": {\"type\": \"object\", \"properties\": {\"item\": {\"type\": \"string\"}, \"count\": {\"type\": \"integer\"}}}}, " +
            "\"part\": {\"type\": \"string\"}, \"row\": {\"type\": \"integer\"}, \"name\": {\"type\": \"string\"}, \"filter\": {\"type\": \"string\"}}, " +
            "\"required\": [\"action\"]}");
    }

    private static object LettersReport(bool records) => new
    {
        page = LetterWritingPage.Report(),
        offered = PlayerLetters.Offered,
        whyNot = PlayerLetters.WhyNot(),
        rewardKey = PlayerLetters.RewardKey,
        icon = PlayerLetterIcon.Name,
        recipients = PlayerLetters.Recipients().Select(r => new { userId = r.userId, name = r.name }).ToList(),
        counts = new
        {
            written = PlayerLetters.Written,
            toldHost = PlayerLetters.ToldHost,
            answered = PlayerLetterHandler.Answered,
            deliveredAsHost = PlayerLetters.DeliveredAsHost,
            received = PlayerLetters.Received,
            refused = PlayerLetters.Refused,
            itemsSent = PlayerLetters.ItemsSent,
            itemsGivenBack = PlayerLetters.ItemsGivenBack,
            claimed = PlayerLetters.Claimed,
        },
        last = PlayerLetters.LastLetter,
        mailbox = PlayerLetters.InMailbox(),
        mail = PlayerMail.FromGame()?.Describe(),
        records = records ? RecordLetters() : null,
        taleLetterLedger = TaleLetters.LedgerReport().ToList(),
        log = PlayerLetters.Log.ToList(),
    };

    private static List<object> RecordLetters()
    {
        return (NetworkPlayerSaveDataManager.Instance?.AllPlayerData ?? new List<NetworkPlayerData>()).Where(r => r != null).Select(r => (object)new
        {
            user = r.UserID,
            name = HomeRules.PlayerName(r.UserID),
            hasMail = r.HasMail,
            lastDelivery = r.Mail?.LastDeliveryDate,
            letters = (r.Mail?.Letters ?? new List<PlayerMail.Letter>()).Where(l => PlayerLetters.IsPlayerLetter(l.Params)).Select(l => new
            {
                box = l.In.ToString(),
                state = l.State.ToString(),
                letter = PlayerLetters.Describe(l),
                sender = PlayerLetters.SenderOf(l.Params)?.Unresolved,
                items = l.Reward?.variations?.Sum(v => v?.count ?? 0) ?? 0,
            }).ToList(),
        }).ToList();
    }

    private static string LettersTool(string argsJson) => Json(LettersReport(Bool(Args(argsJson), "records")));

    private static string TestLetterTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string action = Str(args, "action") ?? throw new ArgumentException("action is required");
        object result = null;
        switch (action)
        {
            case "send":
            {
                string to = Str(args, "to") ?? throw new ArgumentException("to is required");
                (string userId, string name) recipient = PlayerLetters.Recipients().FirstOrDefault(r =>
                    string.Equals(r.userId, to, StringComparison.OrdinalIgnoreCase) || string.Equals(r.name, to, StringComparison.OrdinalIgnoreCase) ||
                    (r.name ?? "").IndexOf(to, StringComparison.OrdinalIgnoreCase) >= 0);
                if (recipient.userId == null)
                {
                    throw new ArgumentException($"no player '{to}' to write to (letters' recipients)");
                }

                List<PlayerLetters.Stack> stacks = PlayerLetters.BackpackStacks();
                List<(Variation, int)> attach = new List<(Variation, int)>();
                foreach (JToken token in args["items"] as JArray ?? new JArray())
                {
                    string item = token.Value<string>("item") ?? "";
                    int count = token.Value<int?>("count") ?? 1;
                    PlayerLetters.Stack stack = stacks.FirstOrDefault(s => string.Equals(s.Name, item, StringComparison.OrdinalIgnoreCase) ||
                                                                           string.Equals(s.Variation.ItemType?.name, item, StringComparison.OrdinalIgnoreCase))
                                                ?? stacks.FirstOrDefault(s => (s.Name ?? "").IndexOf(item, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                                              (s.Variation.ItemType?.name ?? "").IndexOf(item, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (stack == null)
                    {
                        throw new ArgumentException($"no '{item}' in the backpack");
                    }

                    attach.Add((stack.Variation, count));
                }

                string why = PlayerLetters.Send(recipient.userId, Str(args, "text") ?? "", attach, "test_letter");
                result = new { sent = why == null, why, to = recipient.name };
                break;
            }

            case "desk":
            {
                MailManager manager = MailManager.Instance ?? throw new InvalidOperationException("no world loaded (no MailManager)");
                manager.OpenRootMailState();
                result = new { desk = "opened" };
                break;
            }

            case "open":
            {
                LetterDeskUIScreen desk = UnityEngine.Object.FindObjectsOfType<LetterDeskUIScreen>().FirstOrDefault(d => d != null && d.isActiveAndEnabled)
                                          ?? throw new InvalidOperationException("the letter desk's screen is not open (action desk)");
                Button write = LetterWritingPage.DeskButton(desk);
                result = new { deskButton = write != null, deskButtonShown = write != null && write.gameObject.activeInHierarchy, opened = LetterWritingPage.Open(desk) != null };
                break;
            }

            case "press":
            {
                LetterWritingPage page = LetterWritingPage.Current ?? throw new InvalidOperationException("the writing page is not open");
                string part = Str(args, "part") ?? throw new ArgumentException("part is required");
                switch (part)
                {
                    case "to": page.PressTo(); break;
                    case "write": page.PressWrite(); break;
                    case "attach": page.PressAttach(true); break;
                    case "done": page.PressAttach(false); break;
                    case "more": page.PressMore(); break;
                    case "row": page.PressRow(Int(args, "row") ?? throw new ArgumentException("row is required")); break;
                    case "send": page.PressSend(); break;
                    case "cancel": page.Close("cancel (test)"); break;
                    case "back": LetterWritingPage.OnDeskBack(); break;
                    default: throw new ArgumentException($"no part '{part}'");
                }

                result = new { pressed = part };
                break;
            }

            case "icon":
                PlayerLetterIcon.Name = Str(args, "name") ?? "";
                result = new { icon = PlayerLetterIcon.Name, found = PlayerLetterIcon.Sprite != null };
                break;

            case "sprites":
            {
                string filter = Str(args, "filter") ?? "";
                result = new
                {
                    sprites = Resources.FindObjectsOfTypeAll<Sprite>().Where(s => s != null && s.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        .Select(s => s.name).Distinct().OrderBy(n => n).Take(200).ToList(),
                };
                break;
            }

            default:
                throw new ArgumentException($"no action '{action}'");
        }

        return Json(new { result, letters = LettersReport(records: false) });
    }
}
