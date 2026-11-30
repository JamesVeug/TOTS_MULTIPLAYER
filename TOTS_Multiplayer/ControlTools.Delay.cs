using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RealtimeService.Scenes;

namespace Multiplayer;

/// <summary>The delay test aid (EDGE-CASES "Test aids" 1): <c>multiplayer_test_delay</c>, over <see cref="PacketDelay"/>.</summary>
internal static partial class ControlTools
{
    private static void RegisterDelay(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "test_delay",
            "TEST AID (EDGE-CASES test aid 1): make the packets this game receives arrive late, as a slow connection would. Run it on the " +
            "player who should get its answers late (a client: the host's answers to it; the host: a client's requests to it). Each packet " +
            "of the scope that reaches this game is held 'seconds' before it is handled, in the order it came (a later one queues behind, " +
            "so nothing overtakes). scope 'worldActions' (default: world action requests, results and refusals), 'all' (every packet), " +
            "or 'codes' (packet code names). 'forSeconds': how long new packets are held (default: until off). off: no new packet is held; " +
            "flush: those held are handled now (else at their time). Held packets are dropped once this game is out of the room. Without " +
            "arguments: the aid's state (also the status's worldActions.testDelay). In memory only.",
            (Func<string, string>)TestDelay,
            "{\"type\": \"object\", \"properties\": {" +
            "\"seconds\": {\"type\": \"number\", \"description\": \"How long each packet is held (0.1-600).\"}, " +
            "\"scope\": {\"type\": \"string\", \"enum\": [\"worldActions\", \"all\"], \"description\": \"Which packets (default worldActions).\"}, " +
            "\"codes\": {\"type\": \"array\", \"items\": {\"type\": \"string\"}, \"description\": \"Instead of scope: these packet codes (PacketCodes names).\"}, " +
            "\"forSeconds\": {\"type\": \"number\", \"description\": \"New packets are held for this long from now (0-600; default 0 = until off).\"}, " +
            "\"off\": {\"type\": \"boolean\", \"description\": \"Hold no new packet.\"}, " +
            "\"flush\": {\"type\": \"boolean\", \"description\": \"With off: handle the held ones now.\"}}}");
    }

    private static string TestDelay(string argsJson)
    {
        JObject args = Args(argsJson);
        if (Bool(args, "off"))
        {
            PacketDelay.Stop(Bool(args, "flush"));
            return Json(PacketDelay.Report());
        }

        double? seconds = Number(args, "seconds");
        if (seconds == null)
        {
            return Json(PacketDelay.Report());
        }

        if (seconds < 0.1 || seconds > 600)
        {
            throw new ArgumentException("'seconds' must be 0.1-600");
        }

        double forSeconds = Number(args, "forSeconds") ?? 0;
        if (forSeconds < 0 || forSeconds > 600)
        {
            throw new ArgumentException("'forSeconds' must be 0-600");
        }

        HashSet<PacketCodes> codes;
        string scopeName;
        if (args["codes"] is JArray array && array.Count > 0)
        {
            codes = new HashSet<PacketCodes>();
            foreach (string name in array.Select(t => (string)t))
            {
                if (!Enum.TryParse(name, true, out PacketCodes code))
                {
                    throw new ArgumentException($"no packet code '{name}'");
                }

                codes.Add(code);
            }

            scopeName = "codes " + string.Join(", ", codes);
        }
        else
        {
            string scope = Str(args, "scope") ?? "worldActions";
            switch (scope)
            {
                case "worldActions":
                    codes = new HashSet<PacketCodes>(PacketDelay.WorldActionCodes);
                    break;
                case "all":
                    codes = null;
                    break;
                default:
                    throw new ArgumentException("'scope' must be worldActions or all");
            }

            scopeName = scope;
        }

        PacketDelay.Start((float)seconds, codes, scopeName, (float)forSeconds);
        return Json(PacketDelay.Report());
    }
}
