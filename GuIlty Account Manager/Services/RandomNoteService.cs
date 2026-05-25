using System;

namespace GuIltyAccountManager.Services
{
    public static class RandomNoteService
    {
        private static readonly string[] Notes =
        {
            "enjoy the gift!",
            "thanks for playing!",
            "hope you like it",
            "for my buddy",
            "happy grinding",
            "you deserve this",
            "from your friend",
            "have fun!",
            "gg!",
            "here you go",
            "gift for you",
            "stay awesome",
            "thanks for the help",
            "appreciate you",
            "party time",
            "lets gooo",
            "W gift",
            "tysm",
            "for the event",
            "cheers"
        };

        public static string Generate() =>
            Notes[Random.Shared.Next(Notes.Length)];
    }
}
