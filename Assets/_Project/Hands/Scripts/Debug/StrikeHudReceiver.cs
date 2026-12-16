using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace PunchAR.Hand3D
{
    [Serializable]
    internal sealed class StrikeHudHand
    {
        public string state;
        public float returned_fraction;
        public int held_ms;
        public int cooldown_ms;
        public StrikeHudMotion motion;
        public StrikeHudDecision last_strike;
    }

    [Serializable]
    internal sealed class StrikeHudMotion
    {
        public string shape;
        public float score;
        public float min_score;
        public float openness;
        public StrikeHudCandidate punch;
        public StrikeHudCandidate palm;
    }

    [Serializable]
    internal sealed class StrikeHudCandidate
    {
        public string source;
        public int grace_age_ms;
        public int confirm_wait_ms;
        public string metric;
        public float progress;
        public float value;
        public float limit;
        public float travel;
        public float travel_limit;
    }

    [Serializable]
    internal sealed class StrikeHudDecision
    {
        public string kind;
        public string shape;
        public float score;
        public float openness;
        public string source;
        public int grace_age_ms;
        public string trigger;
        public bool palm_also_ready;
    }

    [Serializable]
    internal sealed class StrikeHudFrame
    {
        public string type;
        public long t;
        public float return_fraction;
        public int return_hold_ms;
        public StrikeHudHand left;
        public StrikeHudHand right;
    }

    internal sealed class StrikeHudReceiver : IDisposable
    {
        public const int Port = 5007;
        private readonly UdpClient client = new UdpClient(new IPEndPoint(IPAddress.Loopback, Port));
        private IPEndPoint source = new IPEndPoint(IPAddress.Any, 0);

        public StrikeHudFrame ReadLatest()
        {
            StrikeHudFrame latest = null;
            try
            {
                // Only this reader drains the socket. Bound the work if Unity was paused.
                for (int i = 0; i < 16 && client.Available > 0; i++)
                {
                    byte[] packet = client.Receive(ref source);
                    try
                    {
                        var frame = JsonUtility.FromJson<StrikeHudFrame>(Encoding.UTF8.GetString(packet));
                        if (frame != null && frame.type == "strike_debug" && frame.left != null && frame.right != null &&
                            (latest == null || frame.t >= latest.t))
                            latest = frame;
                    }
                    catch (ArgumentException) { } // Malformed debug data can be dropped.
                }
            }
            catch (SocketException) { } // Retry on the next Unity update.
            return latest;
        }

        public void Dispose() => client.Dispose();
    }
}
