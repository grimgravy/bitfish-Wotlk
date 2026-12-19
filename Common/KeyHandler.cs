using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Bitfish
{
    public class KeyHandler
    {
        private static readonly string[] WindowTitles =
        {
            "World of Warcraft",
            "Project Epoch"
        };

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = false)]
        private static extern IntPtr SendMessage(
            IntPtr hWnd,
            int message,
            int wParam,
            int lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr FindWindow(
            string className,
            string windowName);

        private static IntPtr FindGameWindow()
        {
            foreach (string title in WindowTitles)
            {
                IntPtr window = FindWindow(null, title);

                if (window != IntPtr.Zero)
                    return window;
            }

            return IntPtr.Zero;
        }

        /// <summary>
        /// Sends a Keydown message(0x100) to the specified window with a Virtual Key
        /// </summary>
        /// <param name="Key">Key to Send</param>
        public static void KeyDown(int Key)
        {
            IntPtr window = FindGameWindow();

            if (window == IntPtr.Zero)
            {
                Console.WriteLine(
                    "Janela do jogo não encontrada. " +
                    "Títulos tentados: World of Warcraft, Project Epoch.");

                return;
            }

            SendMessage(window, 0x100, Key, 0);
        }

        /// <summary>
        /// Sends a Keydup message(0x101) to the specified window with a Virtual Key
        /// </summary>
        /// <param name="Key">Key to Send</param>
        public static void KeyUp(int Key)
        {
            IntPtr window = FindGameWindow();

            if (window == IntPtr.Zero)
                return;

            SendMessage(window, 0x101, Key, 0);
        }

        /// <summary>
        /// Simulates a key press which is a combination of KeyDown and KeyUp.
        /// It also have some slight delay
        /// </summary>
        public static void PressKey(int Key, int msDuration)
        {
            KeyDown(Key);
            Thread.Sleep(msDuration);
            KeyUp(Key);
        }
    }
}
