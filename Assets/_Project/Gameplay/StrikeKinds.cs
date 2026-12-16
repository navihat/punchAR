// Strike kind and hand names, same strings as the "strike" message
// (docs/team/PHAN_CONG.vi.md, "Hợp đồng dữ liệu Python → Unity").
public static class StrikeKinds
{
    public const string PunchStraight = "PUNCH_STRAIGHT";
    public const string Block = "BLOCK";
    public const string OpenPalm = "OPEN_PALM";

    public const string Left = "Left";
    public const string Right = "Right";
    internal const string Both = "Both"; // Paired judgement for the HUD, never a UDP hand value.
}
