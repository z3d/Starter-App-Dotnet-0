namespace StarterApp.Tests.Conventions;

public static class SyntheticLimits
{
    public sealed class Booking
    {
        public const int GraceMinutes = 15;
        public const int MaxNoteLength = 500;
        public const decimal Surcharge = 12.50m;
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
        public static readonly TimeOnly Closes = new(17, 30);
        private const int NoticeDays = 14;
        public static int Notice => NoticeDays;
    }
}
