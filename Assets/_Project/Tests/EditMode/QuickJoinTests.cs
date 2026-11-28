using System.Linq;
using NUnit.Framework;
using WingingIt.Net;

namespace WingingIt.Tests
{
    /// <summary>
    /// Quick-join: a server's LAN answer on the wire, which server a quick-join picks, a real loopback query and answer,
    /// and reading an Edgegap ticket's status and assignment.
    /// </summary>
    public class QuickJoinTests
    {
        static LanDiscovery.ServerInfo Server(string mode, int players, int capacity = 16, ushort port = 7777, string address = "10.0.0.2") =>
            new() { Address = address, Port = port, Mode = mode, Map = "Map_IslandV2", Players = players, Capacity = capacity };

        [Test]
        public void ServerAnswer_RoundTrips()
        {
            var info = Server("Domination", 5, 16, 7780);
            Assert.IsTrue(LanDiscovery.TryDecode(LanDiscovery.Encode(info), "192.168.1.20", out var back));
            Assert.AreEqual("192.168.1.20", back.Address, "the address is where the answer came from");
            Assert.AreEqual(7780, back.Port);
            Assert.AreEqual("Domination", back.Mode);
            Assert.AreEqual("Map_IslandV2", back.Map);
            Assert.AreEqual(5, back.Players);
            Assert.AreEqual(16, back.Capacity);
            Assert.IsFalse(LanDiscovery.TryDecode("HELLO|1|2", "1.2.3.4", out _));
        }

        [Test]
        public void Pick_TakesTheFullestServerOfTheMode_WithRoom()
        {
            var servers = new[]
            {
                Server("Teams", 3, port: 1), Server("Teams", 16, port: 2), Server("Teams", 9, port: 3),
                Server("Banner", 12, port: 4),
            };
            Assert.AreEqual(3, LanDiscovery.Pick(servers, "teams")?.Port, "fullest with room, mode matched without case");
            Assert.AreEqual(4, LanDiscovery.Pick(servers, "Banner")?.Port);
            Assert.IsNull(LanDiscovery.Pick(servers, "RamRoyale"));
            Assert.IsNull(LanDiscovery.Pick(new[] { Server("Teams", 16) }, "Teams"), "a full one isn't joined");
        }

        [Test]
        public void Finder_HearsAResponder_OnLoopback()
        {
            const int port = 47999; // not the real one, so a server running on this PC doesn't answer
            using var responder = new LanDiscovery.Responder(port) { Info = Server("RamRoyale", 2, 8, 7790) };
            using var finder = new LanDiscovery.Finder(port);
            finder.Ask(new[] { "127.0.0.1" });
            for (int i = 0; i < 200 && !finder.Found.Any(); i++)
            {
                System.Threading.Thread.Sleep(5);
                responder.Poll();
                finder.Poll();
            }
            var found = finder.Found.FirstOrDefault(s => s.Address == "127.0.0.1");
            Assert.AreEqual("RamRoyale", found.Mode);
            Assert.AreEqual(7790, found.Port);
            Assert.AreEqual(8, found.Capacity);
        }

        [Test]
        public void Ticket_StatusAndAssignment_AreRead()
        {
            const string searching = "{\"id\":\"abc-123\",\"profile\":\"teams\",\"assignment\":null,\"status\":\"SEARCHING\"}";
            Assert.AreEqual("abc-123", QuickJoin.Field(searching, "id"));
            Assert.AreEqual("SEARCHING", QuickJoin.Field(searching, "status"));
            Assert.IsFalse(QuickJoin.TryAssignment(searching, out _, out _));

            const string assigned = "{\"id\":\"abc-123\",\"status\":\"HOST_ASSIGNED\",\"assignment\":{\"request_id\":\"r1\"," +
                "\"fqdn\":\"f0d1.pr.edgegap.net\",\"public_ip\":\"1.2.3.4\",\"ports\":{\"web\":{\"internal\":80,\"external\":31001}," +
                "\"gameport\":{\"internal\":7777,\"external\":31504,\"protocol\":\"UDP\"}}}}";
            Assert.IsTrue(QuickJoin.TryAssignment(assigned, out string host, out ushort port));
            Assert.AreEqual("1.2.3.4", host, "the address, for the transport");
            Assert.AreEqual(31504, port, "the game port's external port, not the first one listed");
            Assert.AreEqual("teams", QuickJoin.ProfileFor("Teams"));
        }
    }
}
