using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class ModelMenuRenderer : ToolStripProfessionalRenderer
{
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
        e.TextColor=!e.Item.Enabled ? Color.FromArgb(171,185,202) :
            row!=null && row.Checked ? Color.FromArgb(97,226,183) : Color.White;
        TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,e.TextRectangle,e.TextColor,e.TextFormat);
    }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r=e.ImageRectangle;
        var previous=e.Graphics.SmoothingMode;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using(var pen=new Pen(Color.FromArgb(97,226,183),2))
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
