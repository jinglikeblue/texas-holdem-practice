#if !UNITY_WEBGL || UNITY_EDITOR
using System;

namespace Holdem
{
    // Private, length-bounded Windows pipe messages. These are deliberately separate
    // from RoomCommand and RoomMessage and are never routed over HTTP or a game socket.
    [Serializable]
    public sealed class LocalRequest
    {
        public const int Protocol = 4;
        // Only a local confirmation against the same service and roster can close an occupied table.
        public const string ForceStop = "强制关闭";
        public const int MaxBytes = 65536;
        public static bool IsTableAction(string op) => op == "quickTables" || op == "quickReport" ||
            op == "quickCreate" || op == "quickEdit" || op == "quickClose";
        public static string Pipe(int port, int pid) => "HoldemPractice.Local." + port + "." + pid;
        // A stopped tray has no TCP owner to discover. Only a verified, local
        // instance on this private pipe can reactivate its previous settings.
        public static string Parked(int port) => "HoldemPractice.Paused." + port;
        public int Schema = Protocol, Port;
        public long Revision, Epoch, Content, Members;
        public string Op, Instance, Id, Claim, Board, Confirmation, Sources;
        // Management operations are accepted only by the verified Windows pipe.
        public string Code, TableName;
        public int Capacity, SmallBlind, TableRevision, Offset, BuyMin, BuyMax;
        public bool MinManual, MaxManual;
        // Turning off automatic away does not erase the saved number of seconds.
        public bool AutoAway = true;
        public int AwaySeconds = QuickTable.DefaultAwaySeconds;
        public long TableStamp;
    }

    [Serializable]
    public sealed class LocalStatus
    {
        public int Schema = LocalRequest.Protocol, Port, Pid;
        public long Revision, Epoch, Content, Members;
        public bool Ok, Busy, WebReady, Holding, Sharing, DataPresent;
        public bool CanMaintain, CanManageTables, WithTray, Stopped, Lan, AutoStop;
        public int Rooms, Online, Offline, Shares, Holds, Ranked, Total, Pending;
        // A room with only reconnect reservations is as safe to close as an empty service.
        public bool NeedsStopConfirmation => Online > 0;
        public string Version, Instance, Id, Message, Directory, FileState, Backup;
        public string StopBlock, ClearBlock, Board, BoardBlock, Sources, Preview, ImportBlock;
        public int[] Ports;
        public bool NeedsImport, Exclusions;
        public QuickTable[] Tables;
        public QuickTable Table;
        public RoomBuyIn[] Entries;
        public RoomMember[] Participants;
        public int NextOffset;
        public long TableStamp;
    }
}
#endif
