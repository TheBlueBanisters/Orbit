using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class Shelf
{
    sealed class SatelliteCursor : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct IconInfo {
            [MarshalAs(UnmanagedType.Bool)] public bool IsIcon;
            public uint XHotspot,YHotspot;
            public IntPtr Mask,Image;
        }
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon,out IconInfo info);
        [DllImport("user32.dll")] static extern IntPtr CreateIconIndirect(ref IconInfo info);
        [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr cursor);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

        readonly IntPtr handle;
        public readonly Cursor Pointer;

        public SatelliteCursor(Color tone,float zoom) {
            handle=Create(tone,Math.Max(26,Math.Min(64,(int)Math.Round(28*zoom))));
            Pointer=handle==IntPtr.Zero?Cursors.Cross:new Cursor(handle);
        }
        static IntPtr Create(Color tone,int size) {
            using(var bitmap=new Bitmap(size,size,PixelFormat.Format32bppArgb)) {
                using(var g=Graphics.FromImage(bitmap))
                using(var shape=new GraphicsPath()) {
                    var light=SatelliteLook.CoreDotColor(tone);
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.TranslateTransform(size/2,size/2);
                    g.ScaleTransform(size/28f,size/28f);
                    shape.AddBezier(0,-9.7f,1.1f,-2.9f,2.8f,-1.2f,8.9f,0);
                    shape.AddBezier(8.9f,0,2.8f,1.2f,1.1f,2.9f,0,9.7f);
                    shape.AddBezier(0,9.7f,-1.1f,2.9f,-2.8f,1.2f,-8.9f,0);
                    shape.AddBezier(-8.9f,0,-2.8f,-1.2f,-1.1f,-2.9f,0,-9.7f);
                    shape.CloseFigure();
                    using(var outer=new Pen(Color.FromArgb(49,SatelliteLook.OrbitColor(tone)),3.2f) { LineJoin=LineJoin.Round })
                    using(var edge=new Pen(Color.FromArgb(168,32,47,58),1.45f) { LineJoin=LineJoin.Round })
                    using(var fill=new LinearGradientBrush(new PointF(-7,-9),new PointF(7,9),light,tone)) {
                        g.DrawPath(outer,shape); g.DrawPath(edge,shape); g.FillPath(fill,shape);
                    }
                }

                var icon=bitmap.GetHicon();
                try {
                    IconInfo data;
                    if(!GetIconInfo(icon,out data)) return IntPtr.Zero;
                    try {
                        data.IsIcon=false;
                        data.XHotspot=data.YHotspot=(uint)(size/2);
                        return CreateIconIndirect(ref data);
                    } finally {
                        if(data.Mask!=IntPtr.Zero) DeleteObject(data.Mask);
                        if(data.Image!=IntPtr.Zero) DeleteObject(data.Image);
                    }
                } finally { DestroyIcon(icon); }
            }
        }
        public void Dispose() {
            if(handle==IntPtr.Zero) return;
            Pointer.Dispose();
            DestroyCursor(handle);
        }
    }
}
