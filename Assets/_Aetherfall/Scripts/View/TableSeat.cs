// The board's seat at a shared table. With one set, the board decides nothing: orders go to the host, and what happened
// comes back as events.
using Aetherfall.Engine;

namespace Aetherfall.View
{
    public interface ITableSeat
    {
        bool IsHost { get; }
        /// <summary>Why this player may not give that order, or null.</summary>
        string Refusal(Intent intent);
        bool CanDrive(string id);
        void Submit(Intent intent);
        /// <summary>Orders sent and not yet answered.</summary>
        int Unacked { get; }
    }
}
