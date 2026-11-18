namespace RealEstate.desktop.Forms;

partial class MainForm
{
    /// <summary>
    ///  Required designer variable.
    /// </summary>
    private System.ComponentModel.IContainer components = null;

    /// <summary>
    ///  Clean up any resources being used.
    /// </summary>
    /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
    protected override void Dispose(bool disposing)
    {
        if (disposing && (components != null))
        {
            components.Dispose();
        }
        base.Dispose(disposing);
    }

    #region Windows Form Designer generated code

    /// <summary>
    ///  Required method for Designer support - do not modify
    ///  the contents of this method with the code editor.
    /// </summary>
    private void InitializeComponent()
    {
        sidebar = new RealEstate.desktop.Controls.SidebarControl();
        header = new RealEstate.desktop.Controls.HeaderControl();
        contentHost = new RealEstate.desktop.Controls.BufferedPanel();
        SuspendLayout();
        // 
        // sidebar
        // 
        sidebar.Dock = DockStyle.Left;
        sidebar.Location = new Point(0, 0);
        sidebar.Name = "sidebar";
        sidebar.Size = new Size(248, 800);
        sidebar.TabIndex = 0;
        // 
        // header
        // 
        header.Dock = DockStyle.Top;
        header.Location = new Point(248, 0);
        header.Name = "header";
        header.Size = new Size(1032, 64);
        header.TabIndex = 1;
        // 
        // contentHost
        // 
        contentHost.BackColor = Color.FromArgb(250, 248, 244);
        contentHost.Dock = DockStyle.Fill;
        contentHost.Location = new Point(248, 64);
        contentHost.Name = "contentHost";
        contentHost.Size = new Size(1032, 736);
        contentHost.TabIndex = 2;
        // 
        // MainForm
        // 
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.FromArgb(250, 248, 244);
        ClientSize = new Size(1280, 800);
        Controls.Add(contentHost);
        Controls.Add(header);
        Controls.Add(sidebar);
        MinimumSize = new Size(1024, 640);
        Name = "MainForm";
        StartPosition = FormStartPosition.CenterScreen;
        Text = "Real Estate CRM System";
        ResumeLayout(false);
    }

    #endregion

    private RealEstate.desktop.Controls.SidebarControl sidebar;
    private RealEstate.desktop.Controls.HeaderControl header;
    private RealEstate.desktop.Controls.BufferedPanel contentHost;
}
