using System;

namespace Holdem
{
    // One tracker per game socket. Timestamps are monotonic milliseconds on the
    // same client. A missing sample has no effect on connection/seat deadlines.
    public sealed class RoomLatency
    {
        public const int Unknown = -1;
        public const double TimeoutMs = 3000, StaleMs = 15000;
        string pending;
        double sentAt, receivedAt, sample = Unknown;
        bool tagged, unambiguous;
        int outstanding;

        public void Sent(string id, double now)
        {
            // Starting the next heartbeat must not make a timed-out value visible again.
            if (pending != null && now - sentAt >= TimeoutMs) sample = Unknown;
            pending = id;
            sentAt = now;
            if (!tagged) unambiguous = ++outstanding == 1;
        }

        public void Reply(string id, double now)
        {
            // Protocol 6 peers before 0.9.20 return an unnumbered pong. After
            // overlapping probes, drain those replies without guessing their RTT.
            if (string.IsNullOrEmpty(id))
            {
                if (tagged || outstanding == 0 || --outstanding != 0 || !unambiguous) return;
            }
            else
            {
                if (id != pending) return;
                tagged = true;
                outstanding = 0;
            }
            if (pending == null) return;
            pending = null;
            receivedAt = now;
            double elapsed = now - sentAt;
            sample = elapsed >= 0 && elapsed < TimeoutMs ? elapsed : Unknown;
        }

        public void Invalidate()
        {
            // Preserve the count of old, unnumbered replies until they arrive.
            pending = null;
            sample = Unknown;
        }

        public double Read(double now) =>
            (pending != null && now - sentAt >= TimeoutMs) || now - receivedAt >= StaleMs ? Unknown : sample;

        // Both platforms round only for the label, preserving sub-millisecond
        // loopback timing and a separate state for an unknown round trip.
        public static int Display(double ms)
        {
            if (!(ms >= 0 && ms < TimeoutMs)) return Unknown;
            return ms < 1 ? 0 : Math.Min(1000, (int)Math.Floor(ms + .5));
        }

        public static int Bars(int value) => value < 0 ? 0 : value <= 80 ? 3 : value <= 150 ? 2 : 1;
        public static string Label(int value) =>
            value < 0 ? "— ms" : value == 0 ? "<1 ms" : value > 999 ? "999+ ms" : value + " ms";
    }
}
