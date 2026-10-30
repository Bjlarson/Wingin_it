using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace WingingIt.Net
{
    /// <summary>
    /// Finding a server on the local network with no matchmaker (development, the PC + phone cross-play test): a
    /// client broadcasts a query on <see cref="Port"/> (and sends it straight to any address it's told about), and every
    /// server listening there answers with what it runs, who's on it and its game port (<see cref="ServerInfo"/>).
    /// Both sides poll their socket from the main thread, so nothing here runs on a thread of its own.
    /// </summary>
    public static class LanDiscovery
    {
        public const int Port = 47777;
        const string Query = "WINGINGIT1?";
        const string Answer = "WINGINGIT1|";

        public struct ServerInfo
        {
            public string Address;
            public ushort Port;
            /// <summary>The game mode card's id (<see cref="Match.GameModeInfo.Id"/>).</summary>
            public string Mode;
            public string Map;
            public int Players;
            public int Capacity;

            public bool HasRoom => Players < Capacity;
            public override string ToString() => $"{Mode} on {Map} at {Address}:{Port}, {Players}/{Capacity}";
        }

        public static string Encode(ServerInfo s) =>
            string.Join("|", Answer.TrimEnd('|'), s.Port.ToString(CultureInfo.InvariantCulture), s.Mode, s.Map,
                s.Players.ToString(CultureInfo.InvariantCulture), s.Capacity.ToString(CultureInfo.InvariantCulture));

        /// <summary>A server's answer, from <paramref name="address"/>; false for anything else.</summary>
        public static bool TryDecode(string text, string address, out ServerInfo info)
        {
            info = default;
            if (text == null || !text.StartsWith(Answer, StringComparison.Ordinal))
                return false;
            var parts = text.Split('|');
            if (parts.Length < 6 || !ushort.TryParse(parts[1], out ushort port)
                || !int.TryParse(parts[4], out int players) || !int.TryParse(parts[5], out int capacity))
                return false;
            info = new ServerInfo { Address = address, Port = port, Mode = parts[2], Map = parts[3], Players = players, Capacity = capacity };
            return true;
        }

        /// <summary>
        /// The server a quick-join for <paramref name="mode"/> takes: one running that mode with room, the fullest
        /// first (so players end up together rather than spread one to a server); null if none.
        /// </summary>
        public static ServerInfo? Pick(IEnumerable<ServerInfo> servers, string mode)
        {
            ServerInfo? best = null;
            foreach (var s in servers)
            {
                if (!string.Equals(s.Mode, mode, StringComparison.OrdinalIgnoreCase) || !s.HasRoom)
                    continue;
                if (best == null || s.Players > best.Value.Players)
                    best = s;
            }
            return best;
        }

        /// <summary>A server's side: answers every query with what <see cref="Info"/> says now.</summary>
        public sealed class Responder : IDisposable
        {
            readonly UdpClient _socket;
            public ServerInfo Info;

            public Responder(int port = LanDiscovery.Port)
            {
                _socket = new UdpClient();
                _socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _socket.Client.Bind(new IPEndPoint(IPAddress.Any, port));
            }

            /// <summary>Answers the queries waiting. Call every frame or so.</summary>
            public void Poll()
            {
                try
                {
                    while (_socket.Available > 0)
                    {
                        var from = new IPEndPoint(IPAddress.Any, 0);
                        byte[] data = _socket.Receive(ref from);
                        if (Encoding.ASCII.GetString(data) != Query)
                            continue;
                        byte[] reply = Encoding.ASCII.GetBytes(Encode(Info));
                        _socket.Send(reply, reply.Length, from);
                    }
                }
                catch (SocketException e)
                {
                    Debug.LogWarning($"[Net] LAN discovery: {e.Message}");
                }
            }

            public void Dispose() => _socket.Dispose();
        }

        /// <summary>A client's side: sends the query, then collects the answers as they come.</summary>
        public sealed class Finder : IDisposable
        {
            readonly UdpClient _socket;
            readonly int _port;
            readonly Dictionary<string, ServerInfo> _found = new();

            public IEnumerable<ServerInfo> Found => _found.Values;

            public Finder(int port = LanDiscovery.Port)
            {
                _port = port;
                _socket = new UdpClient(0) { EnableBroadcast = true };
            }

            /// <summary>Asks the whole local network, and each of <paramref name="addresses"/> directly.</summary>
            public void Ask(IEnumerable<string> addresses)
            {
                byte[] query = Encoding.ASCII.GetBytes(Query);
                Send(query, new IPEndPoint(IPAddress.Broadcast, _port));
                if (addresses == null)
                    return;
                foreach (string a in addresses)
                    if (!string.IsNullOrWhiteSpace(a) && IPAddress.TryParse(a.Trim(), out var ip))
                        Send(query, new IPEndPoint(ip, _port));
            }

            void Send(byte[] data, IPEndPoint to)
            {
                try { _socket.Send(data, data.Length, to); }
                catch (SocketException e) { Debug.LogWarning($"[Net] LAN discovery to {to}: {e.Message}"); }
            }

            /// <summary>Reads the answers that have come in.</summary>
            public void Poll()
            {
                try
                {
                    while (_socket.Available > 0)
                    {
                        var from = new IPEndPoint(IPAddress.Any, 0);
                        string text = Encoding.ASCII.GetString(_socket.Receive(ref from));
                        if (TryDecode(text, from.Address.ToString(), out var info))
                            _found[$"{info.Address}:{info.Port}"] = info;
                    }
                }
                catch (SocketException e)
                {
                    Debug.LogWarning($"[Net] LAN discovery: {e.Message}");
                }
            }

            public void Dispose() => _socket.Dispose();
        }
    }
}
