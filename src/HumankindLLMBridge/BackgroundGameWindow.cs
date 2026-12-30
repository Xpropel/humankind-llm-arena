using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace HumankindLLMBridge
{
    // Minimize only this game's own Unity window. Continuous background mode
    // leaves an operator a short interval to restore the window and press F8.
    internal static class BackgroundGameWindow
    {
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle,out uint pid);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr handle,int command);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr handle,StringBuilder name,int limit);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent,IntPtr previous,string className,string title);
        private const int MinimizeWithoutActivation=7;
        private static volatile int minimized=-1;
        // Mono may return a zero MainWindowHandle once a game is minimized.
        // Never act on the remembered handle without revalidating PID and class.
        private static IntPtr previous;
        private static bool pending,maintain;
        private static float graceUntil;
        private static int attempts;
        private static float last;
        internal static bool? Minimized => minimized<0 ? (bool?)null : minimized==1;
        internal static void Start(bool enabled,bool persistent)
        {
            maintain=persistent;
            pending=enabled || persistent;
            graceUntil=0;
            attempts=0;
        }

        private static bool GameHandle(IntPtr handle,int pid)
        {
            if(handle==IntPtr.Zero || GetWindowThreadProcessId(handle,out uint owner)==0 || owner!=pid)return false;
            var name=new StringBuilder(128);
            return GetClassName(handle,name,name.Capacity)>0 && name.ToString()=="UnityWndClass";
        }
        private static IntPtr FindGame(Process process)
        {
            if(GameHandle(previous,process.Id))return previous;
            var h=process.MainWindowHandle;
            if(GameHandle(h,process.Id))return h;
            h=IntPtr.Zero;
            for(int i=0;i<64;i++)
            {
                h=FindWindowEx(IntPtr.Zero,h,"UnityWndClass",null);
                if(h==IntPtr.Zero || GameHandle(h,process.Id))return h;
            }
            return IntPtr.Zero;
        }

        internal static void Tick(float now)
        {
            if (Environment.OSVersion.Platform!=PlatformID.Win32NT || now-last<1f)return;
            last=now;
            bool suppress=RenderModeController.IsZeroRender;
            if(!suppress) {pending=false;attempts=0;graceUntil=0;}
            try
            {
                using (var process=Process.GetCurrentProcess())
                {
                    var handle=FindGame(process);
                    if (handle==IntPtr.Zero)
                    {
                        previous=IntPtr.Zero;
                        minimized=-1;
                        return;
                    }
                    previous=handle;
                    bool small=IsIconic(handle);
                    minimized=small?1:0;
                    if (!suppress)return;
                    if (small)
                    {
                        pending=false;
                        attempts=0;
                        graceUntil=0;
                        return;
                    }
                    if (!pending)
                    {
                        if (!maintain)return;
                        if (graceUntil<=0)graceUntil=now+6f;
                        if (now<graceUntil)return;
                    }
                    if (++attempts>4)
                    {
                        pending=false;
                        attempts=0;
                        graceUntil=now+30f;
                        return;
                    }
                    if (GameHandle(handle,process.Id) && RenderModeController.IsZeroRender &&
                        ShowWindowAsync(handle,MinimizeWithoutActivation))
                        Plugin.Log?.LogInfo("[RenderMode] Requested background minimization of the Unity game window.");
                }
            }
            catch {pending=false;minimized=-1;}
        }
    }
}
