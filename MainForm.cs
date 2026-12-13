namespace GraphicsShop;

public class MainForm : Form
{
    public MainForm()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "GraphicsShop";
        ClientSize = new Size(1000, 700);
        StartPosition = FormStartPosition.CenterScreen;

        var menu = new MenuStrip();

        var fileMenu = new ToolStripMenuItem("&File");
        fileMenu.DropDownItems.Add(new ToolStripMenuItem("&Close", null, (_, _) => Close()));

        var bulkMenu = new ToolStripMenuItem("&Bulk");
        bulkMenu.DropDownItems.Add(new ToolStripMenuItem("&Resize...", null, (_, _) =>
        {
            using var dlg = new BulkResizeDialog();
            dlg.ShowDialog(this);
        }));
        bulkMenu.DropDownItems.Add(new ToolStripMenuItem("Re&name...", null, (_, _) =>
        {
            using var dlg = new BulkRenameDialog();
            dlg.ShowDialog(this);
        }));

        menu.Items.Add(fileMenu);
        menu.Items.Add(bulkMenu);

        MainMenuStrip = menu;
        Controls.Add(menu);
    }
}
