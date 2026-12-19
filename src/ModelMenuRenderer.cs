using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class ModelMenuRenderer : ToolStripProfessionalRenderer
{
    static readonly Color Accent=Color.FromArgb(97,226,183),Muted=Color.FromArgb(171,185,202);
    public ModelMenuRenderer() { RoundedEdges=false; }
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        e.Graphics.Clear(e.ToolStrip.BackColor);
    }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using(var pen=new Pen(Color.FromArgb(71,82,98)))
            e.Graphics.DrawRectangle(pen,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
    }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if(!e.Item.Selected || !e.Item.Enabled)return;
        using(var brush=new SolidBrush(Color.FromArgb(47,61,77)))
            e.Graphics.FillRectangle(brush,1,0,e.Item.Width-1,e.Item.Height);
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var row=e.Item as ToolStripMenuItem;
        e.TextColor=!e.Item.Enabled ? Muted : row!=null && row.Checked ? Accent : Color.White;
        // WinForms pads the item beyond the menu's right edge. Centre on
        // the visible menu itself, ignoring the check and arrow margins.
        var bounds=new Rectangle(-e.Item.Bounds.Left,0,e.ToolStrip.ClientSize.Width,e.Item.Height);
        TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,bounds,e.TextColor,
            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|
            TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
    }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        if(e.Item==null || (e.Direction!=ArrowDirection.Left && e.Direction!=ArrowDirection.Right)){
            e.ArrowColor=Muted;
            base.OnRenderArrow(e);
            return;
        }
        var r=e.ArrowRectangle;
        float x=r.Left+r.Width*.5f,y=(e.Item.Height-1)*.5f;
        float size=e.Item.Height*.115f,dx=size*.53f*(e.Direction==ArrowDirection.Left?-1:1);
        var prior=e.Graphics.SmoothingMode;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using(var pen=new Pen(e.Item.Selected && e.Item.Enabled?Accent:Muted,size*.43f)){
            pen.StartCap=pen.EndCap=LineCap.Round;
            pen.LineJoin=LineJoin.Round;
            e.Graphics.DrawLines(pen,new[]{new PointF(x-dx,y-size),new PointF(x+dx,y),new PointF(x-dx,y+size)});
        }
        e.Graphics.SmoothingMode=prior;
    }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r=e.ImageRectangle;
        var previous=e.Graphics.SmoothingMode;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using(var pen=new Pen(Accent,2))
        {
            int cx=r.Left+r.Width/2, cy=e.Item.Height/2;
            e.Graphics.DrawLines(pen,new[]{new Point(cx-5,cy),new Point(cx-1,cy+4),new Point(cx+6,cy-4)});
        }
        e.Graphics.SmoothingMode=previous;
    }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using(var pen=new Pen(Color.FromArgb(64,75,88)))
            e.Graphics.DrawLine(pen,8,e.Item.Height/2,e.Item.Width-8,e.Item.Height/2);
    }
}
