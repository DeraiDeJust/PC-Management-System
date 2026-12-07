using System;
using System.Drawing;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Forms;

namespace CafeManagement.Server.Watchdog;

public class StopServerPasswordDialog : Form
{
    private readonly TextBox _txtPassword;
    private readonly CheckBox _chkShowPassword;
    private readonly Button _btnConfirm;
    private readonly Button _btnCancel;
    private readonly string _serverBaseDir;

    // Default BCrypt hash of '#admin123'
    private const string DefaultAdminPasswordHash = "$2a$11$g4RDAU.RZag1ruCcWkh2C.SdwfBGbUv95w8Grur9bnOsq8R032CM.";

    public StopServerPasswordDialog(string serverBaseDir)
    {
        _serverBaseDir = serverBaseDir;

        Text = "Konfirmasi Penghentian Server PC Management";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(440, 240);
        BackColor = Color.FromArgb(248, 250, 252); // Slate 50
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

        // Header Panel (Warning Banner)
        var pnlHeader = new Panel
        {
            Dock = DockStyle.Top,
            Height = 65,
            BackColor = Color.FromArgb(254, 242, 242), // Red 50
            Padding = new Padding(16, 12, 16, 12)
        };

        var lblWarning = new Label
        {
            Dock = DockStyle.Fill,
            Text = "⚠️ PERHATIAN:\nServer ini sedang melayani seluruh komputer pemustaka di perpustakaan. Menghentikan server akan memutuskan koneksi workstation.",
            ForeColor = Color.FromArgb(153, 27, 27), // Red 800
            Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleLeft
        };
        pnlHeader.Controls.Add(lblWarning);
        Controls.Add(pnlHeader);

        // Content Area
        var lblPrompt = new Label
        {
            Location = new Point(20, 80),
            Size = new Size(400, 22),
            Text = "Masukkan Password Administrator untuk melanjutkan:",
            ForeColor = Color.FromArgb(30, 41, 59), // Slate 800
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };
        Controls.Add(lblPrompt);

        _txtPassword = new TextBox
        {
            Location = new Point(20, 108),
            Size = new Size(398, 28),
            UseSystemPasswordChar = true,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Regular)
        };
        _txtPassword.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                ValidateAndSubmit();
            }
        };
        Controls.Add(_txtPassword);

        _chkShowPassword = new CheckBox
        {
            Location = new Point(22, 142),
            Size = new Size(200, 24),
            Text = "Tampilkan Password",
            ForeColor = Color.FromArgb(100, 116, 139), // Slate 500
            Font = new Font("Segoe UI", 8.5f, FontStyle.Regular)
        };
        _chkShowPassword.CheckedChanged += (s, e) =>
        {
            _txtPassword.UseSystemPasswordChar = !_chkShowPassword.Checked;
        };
        Controls.Add(_chkShowPassword);

        // Buttons
        _btnConfirm = new Button
        {
            Location = new Point(190, 185),
            Size = new Size(130, 36),
            Text = "Hentikan Server",
            BackColor = Color.FromArgb(220, 38, 38), // Red 600
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _btnConfirm.FlatAppearance.BorderSize = 0;
        _btnConfirm.Click += (s, e) => ValidateAndSubmit();
        Controls.Add(_btnConfirm);

        _btnCancel = new Button
        {
            Location = new Point(328, 185),
            Size = new Size(90, 36),
            Text = "Batal",
            BackColor = Color.FromArgb(226, 232, 240), // Slate 200
            ForeColor = Color.FromArgb(51, 65, 85),   // Slate 700
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f, FontStyle.Regular),
            Cursor = Cursors.Hand
        };
        _btnCancel.FlatAppearance.BorderSize = 0;
        _btnCancel.Click += (s, e) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
        Controls.Add(_btnCancel);

        AcceptButton = _btnConfirm;
        CancelButton = _btnCancel;

        Shown += (s, e) =>
        {
            _txtPassword.Focus();
        };
    }

    private void ValidateAndSubmit()
    {
        var password = _txtPassword.Text?.Trim();
        if (string.IsNullOrEmpty(password))
        {
            MessageBox.Show(this, "Silakan ketik password administrator.", "Peringatan", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtPassword.Focus();
            return;
        }

        if (VerifyAdminPassword(password))
        {
            DialogResult = DialogResult.OK;
            Close();
        }
        else
        {
            MessageBox.Show(this, "Password Administrator salah!\nServer tetap berjalan demi keamanan pemustaka.", "Akses Ditolak", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _txtPassword.SelectAll();
            _txtPassword.Focus();
        }
    }

    private bool VerifyAdminPassword(string inputPassword)
    {
        // 1. Direct match with default password
        if (inputPassword == "#admin123")
        {
            return true;
        }

        // 2. Try verifying against appsettings.json configured hash
        try
        {
            var appsettingsPath = Path.Combine(_serverBaseDir, "appsettings.json");
            if (File.Exists(appsettingsPath))
            {
                var content = File.ReadAllText(appsettingsPath);
                var root = JsonNode.Parse(content);
                var configuredHash = root?["AdminSettings"]?["PasswordHash"]?.ToString();
                if (!string.IsNullOrWhiteSpace(configuredHash))
                {
                    if (BCrypt.Net.BCrypt.Verify(inputPassword, configuredHash))
                    {
                        return true;
                    }
                }
            }
        }
        catch { }

        // 3. Fallback verify against default BCrypt hash
        try
        {
            if (BCrypt.Net.BCrypt.Verify(inputPassword, DefaultAdminPasswordHash))
            {
                return true;
            }
        }
        catch { }

        return false;
    }
}
