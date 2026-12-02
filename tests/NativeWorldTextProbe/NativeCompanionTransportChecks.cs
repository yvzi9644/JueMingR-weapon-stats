using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionTransportChecks
    {
        internal static void Run()
        {
            var host=AppDomain.CurrentDomain.GetAssemblies();var assembly=Array.Find(host,a=>a.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection",false)!=null);
            var type=assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection");var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
            object transport=Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{"127.0.0.1",((IPEndPoint)listener.LocalEndpoint).Port},null);
            var packet=new byte[]{7,0,5,1,2,3,4};
            var server=Task.Run(()=>{using(var socket=listener.AcceptTcpClient())using(var stream=socket.GetStream()){stream.Write(packet,0,1);stream.Write(packet,1,3);stream.Write(packet,4,3);var read=new byte[7];int count=0;while(count<read.Length){int n=stream.Read(read,count,read.Length-count);if(n==0)throw new EndOfStreamException();count+=n;}return read;}});
            try
            {
                Call(transport,"Start");byte[] received=null;NativeQuickItemChecks.Until(()=>{received=(byte[])Call(transport,"Receive");return received!=null;});
                Require(received.Length==5 && received[0]==5 && received[4]==4,"real TCP split reads preserve exact frame");
                Call(transport,"Send",packet);Require(server.Wait(5000) && System.Linq.Enumerable.SequenceEqual(server.Result,packet),"real independent TCP exact send");
            }
            finally{((IDisposable)transport).Dispose();listener.Stop();}
            DeathFence(type);
            SteamFlowFaults(assembly);
            SteamDeathFence(assembly, false);
            SteamDeathFence(assembly, true);
        }
        private static void DeathFence(Type type)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            object connection = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port }, null);
            try
            {
                Call(connection, "Start");
                NativeQuickItemChecks.Until(listener.Pending);
                using (var peer = listener.AcceptTcpClient())
                using (var stream = peer.GetStream())
                using (var reader = new BinaryReader(stream))
                {
                    stream.ReadTimeout = 5000;
                    var ping = new byte[] { 3, 0, 154 };
                    Call(connection, "Send", ping);
                    Call(connection, "Send", new byte[] { 4, 0, 5, 72 });
                    Call(connection, "Send", new byte[] { 4, 0, 118, 72 });
                    Require((bool)Get(connection, "HasUnconfirmedDeath") && (bool)Call(connection, "CloseAfterDeath"),
                        "detached TCP death fence is queued after accepted property/death frames");
                    var wire = new List<byte>();
                    for (int i = 0; i < 4; i++)
                    {
                        ushort length = reader.ReadUInt16();
                        wire.Add(reader.ReadBytes(length - 2)[0]);
                    }
                    Require(wire.SequenceEqual(new byte[] { 154, 5, 118, 154 }), "real TCP sends all predeath frames and then the native death fence in order");
                    stream.Write(ping, 0, ping.Length);
                    NativeQuickItemChecks.Until(() => (long)Get(connection, "receivedPings") == 1);
                    Require(!(bool)Get(connection, "DeathConfirmed") && !(bool)Get(connection, "Finished"),
                        "an older same-stream ping does not acknowledge the death or close the socket");
                    stream.Write(ping, 0, ping.Length);
                    NativeQuickItemChecks.Until(() => (bool)Get(connection, "Finished"));
                    Require((bool)Get(connection, "DeathConfirmed") && stream.ReadByte() == -1,
                        "only the fresh native fence reply closes the retired TCP flow, without a host update");
                }
            }
            finally { ((IDisposable)connection).Dispose(); listener.Stop(); }
            Console.WriteLine("PASS real companion TCP ordered retirement with an older outstanding ping; pinned server death consumer tested separately.");
        }
        private static void SteamFlowFaults(Assembly assembly)
        {
            var bridge=SteamFixture(assembly);var flows=(IDictionary)Get(bridge,"flows");var connectionType=assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection");
            var bad=Guid.NewGuid();var good=Guid.NewGuid();var sendBad=Guid.NewGuid();
            Func<ulong,Guid,bool,object> add=(peer,id,server)=>
            {
                var c=Activator.CreateInstance(connectionType,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{new Action<byte[]>(p=>{}),new Action(()=>{})},null);
                AddSteamFlow(bridge,peer,id,server,c);return c;
            };
            var badConnection=add(2,bad,false);var healthy=add(3,good,false);var sendFailure=add(2,sendBad,true);
            ulong lobby=Main.LobbyId;int mode=Main.netMode;bool menu=Main.gameMenu;Main.LobbyId=100;Main.netMode=1;Main.gameMenu=false;
            FaultSteamApi.Pending.Clear();FaultSteamApi.Fail=sendBad;FaultSteamApi.Reads=0;
            try
            {
                FaultSteamApi.Pending.Enqueue(Tuple.Create(2UL,Envelope(bad,new byte[70000])));
                FaultSteamApi.Pending.Enqueue(Tuple.Create(3UL,Envelope(good,new byte[]{3,0,154})));
                Call(sendFailure,"ReceiveRelay",new byte[]{3,0,154});Call(bridge,"Pump");
                Require((bool)Get(badConnection,"Finished") && (bool)Get(sendFailure,"Finished") && !(bool)Get(healthy,"Finished") && flows.Count==1,"known oversize/input and P2P-send failures retire only their own real stream state");
                var packet=(byte[])Call(healthy,"Receive");Require(packet!=null && packet.Length==1 && packet[0]==154 && FaultSteamApi.Pending.Count==0 && FaultSteamApi.Reads==2,"bounded oversized P2P head is consumed before healthy following stream continues");
                Console.WriteLine("PASS companion Steam stream fault scope using injected API failure boundary and real bridge/connection queues; no Steam SDK handshake/two-PC acceptance.");

                var eofId = Guid.NewGuid();
                var eof = add(2, eofId, true);
                var forwarded = new List<byte[]>();
                FaultSteamApi.Sent = frame =>
                {
                    if (new Guid(frame.Skip(14).Take(16).ToArray()) == eofId) forwarded.Add(frame);
                };
                for (int i = 0; i <= 96; i++) Call(eof, "ReceiveRelay", new byte[] { 5, 0, 74, (byte)i, 0 });
                Call(eof, "Disconnect", "fixture TCP EOF");
                Call(bridge, "Pump");
                Require(forwarded.Count == 96 && forwarded.All(frame => frame[5] == 3) && flows.Count == 2,
                    "the host bridge forwards only its first 96 ready TCP frames at EOF, with no premature close envelope");
                Call(bridge, "Pump");
                Require(forwarded.Count == 98 && forwarded.Take(97).Select(frame => (int)frame[33]).SequenceEqual(Enumerable.Range(0, 97)) &&
                    forwarded[96][5] == 3 && forwarded[97][5] == 5 && flows.Count == 1,
                    "the genuine bridge forwards the final received frame in FIFO before announcing closure, without closing the other role");
            }
            finally{FaultSteamApi.Sent=null;((IDisposable)bridge).Dispose();Main.LobbyId=lobby;Main.netMode=mode;Main.gameMenu=menu;FaultSteamApi.Pending.Clear();}
        }
        private static object SteamFixture(Assembly assembly)
        {
            var bridge=Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionSteamBridge"),true);
            Set(bridge,"steamId",typeof(FaultSteamId));Set(bridge,"network",typeof(FaultSteamApi));Set(bridge,"matchmaking",typeof(FaultSteamApi));Set(bridge,"user",typeof(FaultSteamApi));Set(bridge,"reliable",FaultSend.Reliable);Set(bridge,"resolved",true);Set(bridge,"lobby",100UL);
            return bridge;
        }
        private static void AddSteamFlow(object bridge,ulong peer,Guid id,bool server,object connection)
        {
            var flow=Activator.CreateInstance(bridge.GetType().GetNestedType("Flow",BindingFlags.NonPublic),true);
            Set(flow,"Peer",peer);Set(flow,"Id",id);Set(flow,"Server",server);Set(flow,"Connection",connection);Set(flow,"Opened",DateTime.UtcNow);Set(flow,"Acknowledged",true);
            ((IDictionary)Get(bridge,"flows")).Add(peer+":"+id.ToString("N"),flow);
        }
        private static void SteamDeathFence(Assembly assembly, bool responseSendFails)
        {
            var type=assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection");
            var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
            object[] address={"127.0.0.1",((IPEndPoint)listener.LocalEndpoint).Port};
            var retiring=Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,null,address,null);
            var ordinary=Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,null,address,null);
            var bridge=SteamFixture(assembly);var deadId=Guid.NewGuid();var ordinaryId=Guid.NewGuid();
            AddSteamFlow(bridge,2,deadId,true,retiring);AddSteamFlow(bridge,3,ordinaryId,true,ordinary);
            ulong lobby=Main.LobbyId;int mode=Main.netMode;bool menu=Main.gameMenu;
            Main.LobbyId=100;Main.netMode=1;Main.gameMenu=false;
            Guid previousFailure=FaultSteamApi.Fail;
            try
            {
                var ping=new byte[]{3,0,154};
                FaultSteamApi.Pending.Enqueue(Tuple.Create(2UL,Envelope(deadId,ping)));
                FaultSteamApi.Pending.Enqueue(Tuple.Create(2UL,Envelope(deadId,new byte[]{4,0,5,72})));
                FaultSteamApi.Pending.Enqueue(Tuple.Create(2UL,Envelope(deadId,new byte[]{4,0,118,72})));
                if(responseSendFails)
                {
                    // An earlier server message can be ready for forwarding
                    // before any of this tick's client frames are sent.
                    Call(retiring,"ReceiveRelay",new byte[]{3,0,1});
                    FaultSteamApi.Fail=deadId;
                }
                else FaultSteamApi.Pending.Enqueue(Tuple.Create(2UL,Envelope(deadId,Array.Empty<byte>(),4)));
                FaultSteamApi.Pending.Enqueue(Tuple.Create(3UL,Envelope(ordinaryId,ping)));
                FaultSteamApi.Pending.Enqueue(Tuple.Create(3UL,Envelope(ordinaryId,Array.Empty<byte>(),4)));
                // Model both close envelopes reaching the pump before the
                // OS schedules the TCP worker to deliver any queued byte.
                Call(bridge,"Pump");
                Require(((IDictionary)Get(bridge,"flows")).Count==0 && (bool)Get(ordinary,"stopped"),"a normal Steam close immediately releases an ordinary flow even with an older ping pending");
                Require(!(bool)Get(retiring,"stopped") && (long)Get(retiring,"deathClosePing")==2,"Steam close or response failure transfers the pending death to the existing TCP retirement fence");
                if(responseSendFails)Require(((string)Get(bridge,"Status")).Contains("Steam队友通道发送失败"),"the failed Steam response stays visible while the server independently settles the queued death");
                Call(retiring,"Start");NativeQuickItemChecks.Until(listener.Pending);
                using(var peer=listener.AcceptTcpClient())
                using(var stream=peer.GetStream())
                using(var reader=new BinaryReader(stream))
                {
                    stream.ReadTimeout=5000;
                    var wire=new List<byte>();
                    for(int i=0;i<4;i++)wire.Add(reader.ReadBytes(reader.ReadUInt16()-2)[0]);
                    Require(wire.SequenceEqual(new byte[]{154,5,118,154}),"the host TCP worker emits the accepted Steam death and a fresh fence in sequence after the virtual stream closed");
                    stream.Write(ping,0,ping.Length);
                    NativeQuickItemChecks.Until(()=>(long)Get(retiring,"receivedPings")==1);
                    Require(!(bool)Get(retiring,"DeathConfirmed") && !(bool)Get(retiring,"Finished"),"the previous ping cannot settle the detached Steam death");
                    stream.Write(ping,0,ping.Length);
                    NativeQuickItemChecks.Until(()=>(bool)Get(retiring,"Finished"));
                    Require((bool)Get(retiring,"DeathConfirmed") && stream.ReadByte()==-1,"the original TCP receives settlement and then closes after the Steam virtual stream is gone");
                }
                Console.WriteLine("PASS Steam "+(responseSendFails?"response-send failure":"same-pump virtual close")+" drains an already accepted death through the host's real TCP; ordinary close is immediate. SDK boundary injected.");
            }
            finally
            {
                ((IDisposable)bridge).Dispose();((IDisposable)retiring).Dispose();((IDisposable)ordinary).Dispose();listener.Stop();
                Main.LobbyId=lobby;Main.netMode=mode;Main.gameMenu=menu;FaultSteamApi.Pending.Clear();FaultSteamApi.Fail=previousFailure;
            }
        }
        private static byte[] Envelope(Guid stream,byte[] payload,byte kind=3)
        {using(var s=new MemoryStream())using(var w=new BinaryWriter(s)){w.Write(0x43524d4aU);w.Write((byte)1);w.Write(kind);w.Write(100UL);w.Write(stream.ToByteArray());w.Write(payload);return s.ToArray();}}
        public struct FaultSteamId {public ulong m_SteamID;public FaultSteamId(ulong value){m_SteamID=value;}}
        public enum FaultSend {Reliable}
        // Explicit fault injection at the SDK boundary, not an SDK substitute
        // or evidence of external Steam connectivity/receive ownership.
        public static class FaultSteamApi
        {
            public static readonly Queue<Tuple<ulong,byte[]>> Pending=new Queue<Tuple<ulong,byte[]>>();public static Guid Fail;public static int Reads;
            public static Action<byte[]> Sent;
            public static FaultSteamId GetSteamID(){return new FaultSteamId(1);}
            public static FaultSteamId GetLobbyOwner(FaultSteamId lobby){return new FaultSteamId(1);}
            public static int GetNumLobbyMembers(FaultSteamId lobby){return 3;}
            public static FaultSteamId GetLobbyMemberByIndex(FaultSteamId lobby,int index){return new FaultSteamId((ulong)index+1);}
            public static bool IsP2PPacketAvailable(ref uint size,int channel){size=Pending.Count==0?0U:(uint)Pending.Peek().Item2.Length;return Pending.Count!=0;}
            public static bool ReadP2PPacket(byte[] data,uint capacity,ref uint written,ref FaultSteamId peer,int channel)
            {var value=Pending.Dequeue();written=(uint)Math.Min(value.Item2.Length,(int)capacity);Buffer.BlockCopy(value.Item2,0,data,0,(int)written);peer=new FaultSteamId(value.Item1);Reads++;return true;}
            public static bool SendP2PPacket(FaultSteamId peer,byte[] data,uint size,FaultSend mode,int channel)
            { Sent?.Invoke(data); return new Guid(data.Skip(14).Take(16).ToArray()) != Fail; }
        }
    }
}
