using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using System.ComponentModel;
using System.Runtime.InteropServices;

class OreoLauncher {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Startup {
        public int size;
        public string reserved, desktop, title;
        public int x,y,width,height,columns,rows,fill,flags;
        public short show, reservedSize;
        public IntPtr bytes,input,output,error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Child { public IntPtr process, thread; public int pid,tid; }
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool CreateProcessW(string path, string args, IntPtr pa, IntPtr ta, bool inherit,
        uint flags, IntPtr env, string cwd, ref Startup startup, out Child child);
    [DllImport("kernel32.dll", SetLastError=true)] static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr handle, uint code);

    [STAThread]
    static int Main() {
        try {
            string root=AppDomain.CurrentDomain.BaseDirectory;
            string app=Path.Combine(root,"ClientApp");
            string game=Path.Combine(root,"Game");
            string exe=Path.Combine(app,"BlazorCncnetClient.exe");
            string temp=Path.Combine(root,"RuntimeTemp");
            // Portable builds use Game/Data. Installed clients can point at an
            // external retail directory in config.toml. The engine resolves it.
            foreach(string f in new[]{exe,Path.Combine(game,"Oreo.exe"),
                Path.Combine(root,"Resources","GameCollectionConfig.ini"),Path.Combine(game,"config.toml")})
                if(!File.Exists(f)) throw new FileNotFoundException("请检查 Oreo 安装目录，缺少文件 " + f);
            foreach(string dir in new[]{temp,Path.Combine(root,"Client"),Path.Combine(app,"logs")}) Directory.CreateDirectory(dir);
            Environment.SetEnvironmentVariable("TEMP",temp);
            Environment.SetEnvironmentVariable("TMP",temp);
            Environment.SetEnvironmentVariable("CNCNET_INSTALL_ROOT",root);
            Environment.SetEnvironmentVariable("CNCNET_GAME_DIR",game);
            Startup start=new Startup();
            start.size=Marshal.SizeOf(typeof(Startup));
            Child child;
            // InfiniFrame needs its per-process cache directory before startup.
            const uint CREATE_SUSPENDED = 4;
            if(!CreateProcessW(exe,null,IntPtr.Zero,IntPtr.Zero,false,CREATE_SUSPENDED,IntPtr.Zero,app,ref start,out child))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try {
                Directory.CreateDirectory(Path.Combine(temp,"infiniframe",child.pid.ToString()));
                if(ResumeThread(child.thread)==UInt32.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
            } catch {
                TerminateProcess(child.process,1);
                throw;
            } finally { CloseHandle(child.thread); CloseHandle(child.process); }
            return 0;
        } catch(Exception ex) {
            MessageBox.Show(ex.Message + "\n请使用可写的本地目录，并确认已安装 Microsoft Edge WebView2 运行时。","Oreo",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}
