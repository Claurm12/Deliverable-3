using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

namespace Delivery3
{
    public class UDPLobbyClient : LobbyClient
    {
        public float timeoutSeconds = 5f;

        const int MaxPacketSize = 64 * 1024;

        Socket m_socket;
        EndPoint m_server;
        Thread m_thread;
        volatile bool m_running;
        float m_lastJoin;
        NetworkSimulator m_simulator;

        protected override void Awake()
        {
            base.Awake();
            m_simulator = NetworkSimulator.CreateDedicated(gameObject);
        }

        public override void Connect()
        {
            try { m_server = new IPEndPoint(IPAddress.Parse(serverIp), port); }
            catch (FormatException)
            {
                m_endReason = "Not a valid IP: " + serverIp;
                m_inbox.Enqueue(null);
                return;
            }

            m_socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            m_running = true;
            m_lastHeard = m_lastJoin = Time.realtimeSinceStartup;

            if (m_simulator == null)
                m_simulator = NetworkSimulator.CreateDedicated(gameObject);
            m_simulator.ResetStats();
            m_simulator.ClearQueue();

            // The first SendTo gives the socket its local port. Only then can ReceiveFrom run.
            SendRaw(JoinMessage());
            m_thread = new Thread(ReceiveLoop) { IsBackground = true };
            m_thread.Start();
        }

        void ReceiveLoop()
        {
            byte[] buffer = new byte[MaxPacketSize];
            while (m_running)
            {
                Socket s = m_socket;
                if (s == null) return;
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                int received;
                try { received = s.ReceiveFrom(buffer, ref from); }
                catch (SocketException e)
                {
                    if (e.SocketErrorCode == SocketError.ConnectionReset) continue;
                    return;
                }
                catch (ObjectDisposedException) { return; }

                byte[] payload = new byte[received];
                Array.Copy(buffer, payload, received);
                m_inbox.Enqueue(payload);
            }
        }

        protected override void Update()
        {
            if (m_simulator != null)
                m_simulator.FlushReady(DispatchSimulatedPacket);

            base.Update();
            if (!m_running) return;

            float now = Time.realtimeSinceStartup;
            if (!InRoom && now - m_lastJoin >= 1f)
            {
                m_lastJoin = now;
                SendBytes(JoinMessage());
            }
            if (now - m_lastHeard > timeoutSeconds)
                Close(InRoom ? "Server lost: nothing received for " + timeoutSeconds + " s"
                             : "No answer from " + serverIp + ":" + port);
        }

        void DispatchSimulatedPacket(object target, byte[] message)
        {
            SendRaw(message);
        }

        void SendRaw(byte[] message)
        {
            Socket s = m_socket;
            if (s == null) return;
            try { s.SendTo(message, m_server); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        protected override void SendBytes(byte[] message)
        {
            if (m_simulator != null)
                m_simulator.Enqueue(message, null, DispatchSimulatedPacket);
            else
                SendRaw(message);
        }

        protected override void CloseSocket()
        {
            m_running = false;
            if (m_simulator != null)
                m_simulator.ClearQueue();

            Socket s = m_socket; m_socket = null;
            if (s != null) try { s.Close(); } catch { }
            if (m_thread != null) m_thread.Join(500);
            m_thread = null;
        }

        void OnDestroy()
        {
            if (m_simulator != null)
            {
                Destroy(m_simulator);
                m_simulator = null;
            }
        }

        public override void SendCustomBytes(byte[] payload)
        {
            SendBytes(payload);
        }
    }
}