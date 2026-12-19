using System;
using System.Drawing;
using System.Windows.Forms;

internal static class OverlayBounds
{
    internal static Rectangle Fit(Rectangle desired,Rectangle work,Size minimum)
    {
        int width=Math.Min(work.Width,Math.Max(minimum.Width,desired.Width));
        int height=Math.Min(work.Height,Math.Max(minimum.Height,desired.Height));
        return new Rectangle(Math.Max(work.Left,Math.Min(desired.X,work.Right-width)),
            Math.Max(work.Top,Math.Min(desired.Y,work.Bottom-height)),width,height);
    }

    internal static Rectangle Restore(Preferences p,Rectangle[] areas,Rectangle primary,Size minimum,Size initial,int padding)
    {
        var home=new Rectangle(primary.Left+(primary.Width-initial.Width)/2,
            primary.Bottom-initial.Height-padding,initial.Width,initial.Height);
        if(p.WindowWidth<=0 || p.WindowHeight<=0)return Fit(home,primary,minimum);
        // Compare on long integers. Coordinates may be negative on a second
        // monitor and a damaged settings file must not overflow Rectangle.Right.
        var best=primary;
        long maximum=0;
        foreach(var r in areas){
            long w=Math.Min((long)p.WindowLeft+p.WindowWidth,r.Right)-Math.Max(p.WindowLeft,r.Left);
            long h=Math.Min((long)p.WindowTop+p.WindowHeight,r.Bottom)-Math.Max(p.WindowTop,r.Top);
            if(w>0 && h>0 && w*h>maximum){maximum=w*h;best=r;}
        }
        var requested=new Rectangle(p.WindowLeft,p.WindowTop,p.WindowWidth,p.WindowHeight);
        if(maximum==0){
            requested.X=primary.Left+(primary.Width-Math.Min(primary.Width,p.WindowWidth))/2;
            requested.Y=primary.Bottom-Math.Min(primary.Height,p.WindowHeight)-padding;
        }
        return Fit(requested,best,minimum);
    }
    internal static void Remember(Preferences p,Rectangle rect)
    {
        p.WindowLeft=rect.X;p.WindowTop=rect.Y;p.WindowWidth=rect.Width;p.WindowHeight=rect.Height;
    }
}

sealed partial class Subtitles
{
    [Flags] enum Edge {Move=0,Left=1,Right=2,Top=4,Bottom=8}
    Edge dragEdge;
    Rectangle initialBounds;
    Point mouseOrigin;
    bool dragging;
    Size MinimumOverlay()
    {
        int sourceHeight=(int)Math.Ceiling(sourceFont.GetHeight(96))+2;
        int mainHeight=CanTranslate?(int)Math.Ceiling(translationFont.GetHeight(96))+2:sourceHeight;
        int lines=mainHeight+(Bilingual?sourceHeight+U(4):0);
        int minimum=Math.Max(lines,(int)Math.Ceiling(statusFont.GetHeight(96))+2);
        return new Size(U(555),ToolbarHeight+minimum+U(8));
    }
    void PositionOverlay(bool reset)
    {
        IntPtr hwnd;CaptionService.Chrome(out hwnd);
        var home=Screen.FromHandle(hwnd).WorkingArea;
        var areas=Array.ConvertAll(Screen.AllScreens,s=>s.WorkingArea);
        var settings=reset?new Preferences():preferences;
        Bounds=OverlayBounds.Restore(settings,areas,home,MinimumOverlay(),
            new Size(U(902),U(Bilingual?126:82)),U(44));
        if(reset){LayoutLines();Save();}
    }
    Edge Hit(Point p)
    {
        int d=U(7),corner=U(17);
        bool nearX=p.X<d || p.X>=Width-d,nearY=p.Y<d || p.Y>=Height-d;
        if(!nearX && !nearY)return Edge.Move;
        int x=nearY?corner:d,y=nearX?corner:d;
        return (p.X<x?Edge.Left:p.X>=Width-x?Edge.Right:Edge.Move) |
            (p.Y<y?Edge.Top:p.Y>=Height-y?Edge.Bottom:Edge.Move);
    }
    static Cursor CursorFor(Edge edge)
    {
        switch(edge){
            case Edge.Top: case Edge.Bottom:return Cursors.SizeNS;
            case Edge.Left: case Edge.Right:return Cursors.SizeWE;
            case Edge.Left|Edge.Top:case Edge.Right|Edge.Bottom:return Cursors.SizeNWSE;
            case Edge.Left|Edge.Bottom:case Edge.Right|Edge.Top:return Cursors.SizeNESW;
            default:return Cursors.SizeAll;
        }
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if(e.Button!=MouseButtons.Left)return;
        mouseOrigin=Cursor.Position;initialBounds=Bounds;dragEdge=Hit(e.Location);
        dragging=true;Capture=true;Cursor=CursorFor(dragEdge);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if(!toolbarVisible && Visible){
            TrackToolbar(e.Location,StreamSegments.Now);
            if(toolbarVisible)PaintOverlay();
        }
        if(!dragging){Cursor=CursorFor(Hit(e.Location));return;}
        var pos=Cursor.Position;
        int dx=pos.X-mouseOrigin.X,dy=pos.Y-mouseOrigin.Y;
        var min=MinimumOverlay();
        if(dragEdge==Edge.Move){
            var next=initialBounds;
            next.Offset(dx,dy);
            Bounds=OverlayBounds.Fit(next,Screen.FromPoint(pos).WorkingArea,min);
        }else{
            var r=initialBounds;
            int l=r.Left,t=r.Top,b=r.Bottom,right=r.Right;
            if((dragEdge&Edge.Left)!=0)l=Math.Min(l+dx,right-min.Width);
            if((dragEdge&Edge.Right)!=0)right=Math.Max(right+dx,l+min.Width);
            if((dragEdge&Edge.Top)!=0)t=Math.Min(t+dy,b-min.Height);
            if((dragEdge&Edge.Bottom)!=0)b=Math.Max(b+dy,t+min.Height);
            var work=Screen.FromRectangle(initialBounds).WorkingArea;
            Bounds=OverlayBounds.Fit(Rectangle.FromLTRB(Math.Max(l,work.Left),Math.Max(t,work.Top),
                Math.Min(right,work.Right),Math.Min(b,work.Bottom)),work,min);
            LayoutLines();
        }
    }
    void EndDrag()
    {
        if(!dragging)return;
        dragging=false;Capture=false;
        if(Bounds!=initialBounds)Save();
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if(!Capture)EndDrag();
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if(e.Button==MouseButtons.Left)EndDrag();
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if(m.Msg==0x7e && Visible && sourceFont!=null){ // WM_DISPLAYCHANGE
            OnUI(delegate{PositionOverlay(false);LayoutLines();});
        }
    }
}
