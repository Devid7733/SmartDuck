using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyInformationalVersion("1.1.0")]

namespace SmartDuckSetup
{
    internal static class ShortcutHelper
    {
        public static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string iconPath, string description)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            try
            {
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir });
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconPath + ",0" });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                if (Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            }
            finally
            {
                if (Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    internal static class FolderPicker
    {
        private const uint FosNoChangeDir = 0x00000008;
        private const uint FosPickFolders = 0x00000020;
        private const uint FosForceFileSystem = 0x00000040;
        private const uint FosPathMustExist = 0x00000800;
        private const uint SigdnFileSysPath = 0x80058000;
        private const int ErrorCancelled = unchecked((int)0x800704C7);
        private static readonly Guid ClsidFileOpenDialog = new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
        private static readonly Guid IidShellItem = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");

        [ComImport]
        [Guid("42F85136-DB7E-439C-85F1-E4075D135FC8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr hwndOwner);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName(out IntPtr pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
        }

        [ComImport]
        [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, out IntPtr ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

        public static string ShowDialog(IWin32Window owner, string title, string initialDirectory)
        {
            string selected;
            if (TryShowExplorerDialog(owner, title, initialDirectory, out selected))
                return selected;

            using (var fallback = new FolderBrowserDialog())
            {
                fallback.Description = title;
                fallback.SelectedPath = initialDirectory;
                return fallback.ShowDialog(owner) == DialogResult.OK ? fallback.SelectedPath : null;
            }
        }

        private static bool TryCreateShellItem(string directory, out IShellItem item)
        {
            item = null;
            if (string.IsNullOrEmpty(directory))
                return false;
            return SHCreateItemFromParsingName(directory, IntPtr.Zero, IidShellItem, out item) == 0 && item != null;
        }

        internal static bool CanInitializeExplorerDialog(string initialDirectory)
        {
            Type type = Type.GetTypeFromCLSID(ClsidFileOpenDialog);
            if (type == null) return false;
            object instance = Activator.CreateInstance(type);
            if (instance == null) return false;
            IShellItem initialItem = null;
            IntPtr pathPtr = IntPtr.Zero;
            try
            {
                var dialog = instance as IFileDialog;
                if (dialog == null) return false;
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | FosPickFolders | FosForceFileSystem | FosPathMustExist | FosNoChangeDir);
                dialog.SetTitle("Choose Installation Folder");
                dialog.SetOkButtonLabel("Select Folder");
                if (TryCreateShellItem(initialDirectory, out initialItem))
                {
                    dialog.SetFolder(initialItem);
                    initialItem.GetDisplayName(SigdnFileSysPath, out pathPtr);
                    string resolved = Marshal.PtrToStringUni(pathPtr);
                    return !string.IsNullOrEmpty(resolved);
                }
                return true;
            }
            finally
            {
                if (pathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(pathPtr);
                if (initialItem != null && Marshal.IsComObject(initialItem)) Marshal.FinalReleaseComObject(initialItem);
                if (Marshal.IsComObject(instance)) Marshal.FinalReleaseComObject(instance);
            }
        }

        private static bool TryShowExplorerDialog(IWin32Window owner, string title, string initialDirectory, out string selectedPath)
        {
            selectedPath = null;
            object dialogObj = null;
            IShellItem initialItem = null;
            IShellItem resultItem = null;
            IntPtr pathPtr = IntPtr.Zero;

            try
            {
                Type type = Type.GetTypeFromCLSID(ClsidFileOpenDialog);
                if (type == null) return false;
                dialogObj = Activator.CreateInstance(type);
                var dialog = dialogObj as IFileDialog;
                if (dialog == null) return false;

                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | FosPickFolders | FosForceFileSystem | FosPathMustExist | FosNoChangeDir);
                dialog.SetTitle(title);
                dialog.SetOkButtonLabel("Select Folder");

                if (TryCreateShellItem(initialDirectory, out initialItem))
                    dialog.SetFolder(initialItem);

                int hr = dialog.Show(owner != null ? owner.Handle : IntPtr.Zero);
                if (hr == ErrorCancelled)
                    return true;
                if (hr != 0)
                    Marshal.ThrowExceptionForHR(hr);

                dialog.GetResult(out resultItem);
                if (resultItem == null)
                    return true;

                resultItem.GetDisplayName(SigdnFileSysPath, out pathPtr);
                selectedPath = Marshal.PtrToStringUni(pathPtr);
                return true;
            }
            catch
            {
                selectedPath = null;
                return false;
            }
            finally
            {
                if (pathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(pathPtr);
                if (resultItem != null && Marshal.IsComObject(resultItem)) Marshal.FinalReleaseComObject(resultItem);
                if (initialItem != null && Marshal.IsComObject(initialItem)) Marshal.FinalReleaseComObject(initialItem);
                if (dialogObj != null && Marshal.IsComObject(dialogObj)) Marshal.FinalReleaseComObject(dialogObj);
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private const string AppName = "SmartDuck";
        private const string AppVersion = "1.1.0";
        private const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SmartDuck";
        private const string AudioDuckingRegKey = @"Software\Microsoft\Multimedia\Audio";
        private const string AudioDuckingValueName = "UserDuckingPreference";
        private const string SavedDuckingExistedValue = "SavedDuckingPreferenceExisted";
        private const string SavedDuckingValue = "SavedDuckingPreference";

        private enum Step
        {
            Welcome,
            Options,
            Review,
            Installing,
            Complete
        }

        private readonly Panel[] _pages = new Panel[5];
        private Step _step;
        private string _installDir;
        private Icon _setupIcon;
        private Bitmap _logoImage;
        private TextBox _pathBox;
        private CheckBox _desktopChk;
        private CheckBox _startMenuChk;
        private CheckBox _launchChk;
        private TextBox _reviewPath;
        private Label _reviewOptions;
        private Button _backBtn;
        private Button _nextBtn;
        private Button _cancelBtn;
        private Button _finishBtn;

        public SetupForm()
        {
            InitUi();
            ShowStep(Step.Welcome);
        }

        private void InitUi()
        {
            SuspendLayout();
            Text = "SmartDuck Setup";
            Font = new Font("Segoe UI", 9f);
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(640, 416);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = SystemColors.Window;
            ForeColor = SystemColors.WindowText;

            _setupIcon = Icon.ExtractAssociatedIcon(typeof(SetupForm).Assembly.Location);
            if (_setupIcon != null)
            {
                Icon = _setupIcon;
                _logoImage = _setupIcon.ToBitmap();
            }

            var welcome = CreatePage(Step.Welcome, "Welcome to SmartDuck Setup",
                "This wizard will install SmartDuck for your Windows account.");
            welcome.Controls.Add(CreateLabel(
                "SmartDuck lowers your music automatically when someone speaks in Discord or on a call.",
                28, 134, 524, 48));

            var options = CreatePage(Step.Options, "Choose installation options",
                "Select the installation folder and the options you want to use.");
            var folderLabel = CreateLabel("Installation &folder", 28, 123, 450, 23);
            folderLabel.TabIndex = 0;
            _pathBox = new TextBox
            {
                Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName),
                AccessibleName = "Installation folder",
                AutoCompleteMode = AutoCompleteMode.SuggestAppend,
                AutoCompleteSource = AutoCompleteSource.FileSystemDirectories,
                Bounds = new Rectangle(28, 149, 478, 25),
                TabIndex = 1
            };
            var browseBtn = CreateButton("B&rowse...", 516, 146);
            browseBtn.TabIndex = 2;
            browseBtn.Click += BrowseForFolder;

            _desktopChk = CreateCheckBox("Create a &desktop shortcut", 202, 3);
            _startMenuChk = CreateCheckBox("Create a Start &menu shortcut", 236, 4);
            options.Controls.AddRange(new Control[] { folderLabel, _pathBox, browseBtn, _desktopChk, _startMenuChk });

            var review = CreatePage(Step.Review, "Ready to install SmartDuck",
                "Review your choices, then select Install.");
            review.Controls.Add(CreateLabel("Installation folder", 28, 123, 584, 23));
            _reviewPath = new TextBox
            {
                AccessibleName = "Selected installation folder",
                Bounds = new Rectangle(28, 149, 584, 25),
                ReadOnly = true
            };
            _reviewOptions = CreateLabel("", 28, 198, 584, 110);
            review.Controls.AddRange(new Control[] { _reviewPath, _reviewOptions });

            var progress = CreatePage(Step.Installing, "Installing SmartDuck",
                "Please wait while setup copies the program files and applies your choices.");
            progress.Controls.Add(new ProgressBar
            {
                AccessibleName = "Installation progress",
                Bounds = new Rectangle(28, 135, 584, 20),
                Style = ProgressBarStyle.Marquee
            });

            var complete = CreatePage(Step.Complete, "SmartDuck is installed",
                "Select Finish to close the setup wizard.");
            complete.Controls.Add(CreateLabel(
                "You can uninstall SmartDuck from Installed apps in Windows Settings.",
                28, 133, 584, 25));
            _launchChk = CreateCheckBox("&Launch SmartDuck after setup", 185, 0);
            complete.Controls.Add(_launchChk);

            var footer = new Panel
            {
                BackColor = SystemColors.Control,
                Bounds = new Rectangle(0, 354, 640, 62),
                TabIndex = 1
            };
            _backBtn = CreateButton("< &Back", 300, 16);
            _nextBtn = CreateButton("&Next >", 405, 16);
            _cancelBtn = CreateButton("Cancel", 516, 16);
            _finishBtn = CreateButton("&Finish", 516, 16);
            _backBtn.TabIndex = 0;
            _nextBtn.TabIndex = 1;
            _cancelBtn.TabIndex = 2;
            _finishBtn.TabIndex = 2;
            _backBtn.Click += (s, e) => ShowStep(_step == Step.Review ? Step.Options : Step.Welcome);
            _nextBtn.Click += OnNext;
            _cancelBtn.Click += (s, e) => Close();
            _finishBtn.Click += OnFinish;
            footer.Controls.AddRange(new Control[] { _backBtn, _nextBtn, _cancelBtn, _finishBtn });
            Controls.Add(footer);
            ResumeLayout(false);
        }

        private Panel CreatePage(Step step, string title, string description)
        {
            var page = new Panel
            {
                Bounds = new Rectangle(0, 0, 640, 354),
                TabIndex = 0,
                Visible = false
            };
            var heading = CreateLabel(title, 28, 21, 510, 35);
            heading.Font = new Font(Font.FontFamily, 18f, FontStyle.Bold);
            var intro = CreateLabel(description, 28, 64, 520, 40);
            page.Controls.AddRange(new Control[] { heading, intro });
            page.Controls.Add(new PictureBox
            {
                Bounds = new Rectangle(558, 23, 54, 54),
                Image = _logoImage,
                SizeMode = PictureBoxSizeMode.Zoom
            });
            page.Controls.Add(new Panel
            {
                Bounds = new Rectangle(28, 105, 584, 1),
                BackColor = SystemColors.ControlDark
            });
            _pages[(int)step] = page;
            Controls.Add(page);
            return page;
        }

        private static Label CreateLabel(string text, int x, int y, int width, int height)
        {
            return new Label { Text = text, Bounds = new Rectangle(x, y, width, height) };
        }

        private static Button CreateButton(string text, int x, int y)
        {
            return new Button
            {
                Text = text,
                Bounds = new Rectangle(x, y, 96, 30),
                FlatStyle = FlatStyle.System
            };
        }

        private static CheckBox CreateCheckBox(string text, int y, int tabIndex)
        {
            return new CheckBox
            {
                Text = text,
                Bounds = new Rectangle(28, y, 584, 26),
                TabIndex = tabIndex,
                Checked = true
            };
        }

        private void ShowStep(Step step)
        {
            _step = step;
            bool installing = step == Step.Installing;
            bool complete = step == Step.Complete;

            foreach (Panel page in _pages)
                page.Visible = page == _pages[(int)step];

            _backBtn.Enabled = step == Step.Options || step == Step.Review;
            _backBtn.Visible = !complete;
            _nextBtn.Enabled = !installing;
            _nextBtn.Visible = !complete;
            _nextBtn.Text = step == Step.Review ? "&Install" : "&Next >";
            _cancelBtn.Enabled = !installing;
            _cancelBtn.Visible = !complete;
            _finishBtn.Visible = complete;
            AcceptButton = installing ? null : complete ? _finishBtn : _nextBtn;
            CancelButton = installing || complete ? null : _cancelBtn;

            if (step == Step.Options)
                _pathBox.Focus();
            else if (complete)
                _finishBtn.Focus();
            else if (!installing)
                _nextBtn.Focus();
        }

        private static string ResolveInitialBrowseDirectory(string currentPath)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(currentPath))
                {
                    string candidate = Path.GetFullPath(currentPath.Trim());
                    while (!string.IsNullOrEmpty(candidate))
                    {
                        if (Directory.Exists(candidate))
                            return candidate;
                        candidate = Path.GetDirectoryName(candidate);
                    }
                }
            }
            catch { }

            return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        private void BrowseForFolder(object sender, EventArgs e)
        {
            string initialDir = ResolveInitialBrowseDirectory(_pathBox.Text);
            string selected = FolderPicker.ShowDialog(this, "Choose Installation Folder", initialDir);
            if (string.IsNullOrEmpty(selected))
                return;

            string trimmed = selected.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string folderName = string.IsNullOrEmpty(trimmed) ? string.Empty : Path.GetFileName(trimmed);
            _pathBox.Text = string.Equals(folderName, AppName, StringComparison.OrdinalIgnoreCase)
                ? trimmed
                : Path.Combine(selected, AppName);
        }

        private void OnNext(object sender, EventArgs e)
        {
            switch (_step)
            {
                case Step.Welcome:
                    ShowStep(Step.Options);
                    break;
                case Step.Options:
                    ReviewOptions();
                    break;
                case Step.Review:
                    StartInstall();
                    break;
            }
        }

        private void ReviewOptions()
        {
            try
            {
                string input = _pathBox.Text.Trim();
                if (input.Length == 0)
                    throw new ArgumentException("Choose an installation folder.");

                string fullPath = Path.GetFullPath(input);
                if (string.Equals(fullPath.TrimEnd('\\'), Path.GetPathRoot(fullPath).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Choose a folder inside the drive.");
                if (File.Exists(fullPath))
                    throw new ArgumentException("A file already uses that name. Choose a different folder.");

                _installDir = fullPath;
            }
            catch (Exception ex)
            {
                if (!(ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException))
                    throw;

                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _pathBox.Focus();
                return;
            }

            _pathBox.Text = _installDir;
            _reviewPath.Text = _installDir;
            _reviewOptions.Text = string.Join(Environment.NewLine + Environment.NewLine, new[]
            {
                _desktopChk.Checked ? "Create a desktop shortcut." : "Skip the desktop shortcut.",
                _startMenuChk.Checked ? "Create a Start menu shortcut." : "Skip the Start menu shortcut."
            });
            ShowStep(Step.Review);
        }

        private void StartInstall()
        {
            string dir = _installDir;
            bool desktop = _desktopChk.Checked;
            bool startMenu = _startMenuChk.Checked;
            ShowStep(Step.Installing);

            var worker = new Thread(() =>
            {
                Exception failure = null;
                try
                {
                    InstallFiles(dir, desktop, startMenu, true, true);
                }
                catch (Exception ex)
                {
                    failure = ex;
                }

                BeginInvoke(new Action(() => OnInstallCompleted(failure)));
            });
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        private void OnInstallCompleted(Exception failure)
        {
            if (failure == null)
            {
                ShowStep(Step.Complete);
                return;
            }

            ShowStep(Step.Review);
            MessageBox.Show(this, "Setup could not finish installing SmartDuck.\n\n" + failure.Message,
                Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void OnFinish(object sender, EventArgs e)
        {
            if (_launchChk.Checked)
            {
                try
                {
                    string exe = Path.Combine(_installDir, "SmartDuck.exe");
                    Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = _installDir, UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "SmartDuck was installed, but it could not open.\n\n" + ex.Message,
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }

            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (_step == Step.Installing)
                e.Cancel = true;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                if (_logoImage != null) _logoImage.Dispose();
                if (_setupIcon != null) _setupIcon.Dispose();
            }
        }

        public static void InstallFiles(
            string installDir,
            bool createDesktop,
            bool createStartMenu,
            bool setWindowsCommDoNothing,
            bool registerUninstaller)
        {
            if (File.Exists(Path.Combine(installDir, "SmartDuck.exe")))
                StopRunningSmartDuck();
            Directory.CreateDirectory(installDir);

            ExtractResource("SmartDuck.exe", Path.Combine(installDir, "SmartDuck.exe"));
            ExtractResource("SmartDuck.ico", Path.Combine(installDir, "SmartDuck.ico"));
            ExtractResource("LICENSE", Path.Combine(installDir, "SmartDuck-LICENSE.txt"));

            string cfgDest = Path.GetFullPath(Path.Combine(installDir, "config.json"));
            bool createdConfig = false;
            try
            {
                ExtractResource("config.json", cfgDest, FileMode.CreateNew);
                createdConfig = true;
            }
            catch (IOException ex)
            {
                // An existing settings file may predate SmartDuck.
                if (ex.HResult != unchecked((int)0x80070050) && ex.HResult != unchecked((int)0x800700B7))
                    throw;
            }

            // Copy setup executable itself so Windows Add/Remove Programs can call --uninstall
            string uninstallerExe = Path.Combine(installDir, "SmartDuck-Setup.exe");
            string selfPath = Application.ExecutablePath;
            if (!string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(uninstallerExe), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(selfPath, uninstallerExe, true);
            }

            string targetExe = Path.Combine(installDir, "SmartDuck.exe");
            string icoPath = Path.Combine(installDir, "SmartDuck.ico");

            if (createDesktop)
            {
                string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "SmartDuck.lnk");
                ShortcutHelper.CreateShortcut(desktopLnk, targetExe, installDir, icoPath, "SmartDuck - Automatic Music Ducking");
            }

            if (createStartMenu)
            {
                string startLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "SmartDuck.lnk");
                ShortcutHelper.CreateShortcut(startLnk, targetExe, installDir, icoPath, "SmartDuck - Automatic Music Ducking");
            }

            bool hasDuckingBackupToSave = false;
            bool prevDuckingExisted = false;
            int prevDuckingPref = 0;

            if (setWindowsCommDoNothing)
            {
                try
                {
                    if (registerUninstaller)
                    {
                        bool alreadySaved = false;
                        using (var existingUninstall = Registry.CurrentUser.OpenSubKey(UninstallRegKey))
                        {
                            if (existingUninstall != null && existingUninstall.GetValue(SavedDuckingExistedValue) != null)
                                alreadySaved = true;
                        }

                        if (!alreadySaved)
                        {
                            using (var audioKey = Registry.CurrentUser.OpenSubKey(AudioDuckingRegKey))
                            {
                                object raw = audioKey != null ? audioKey.GetValue(AudioDuckingValueName) : null;
                                if (raw is int)
                                {
                                    prevDuckingExisted = true;
                                    prevDuckingPref = (int)raw;
                                }
                            }
                            hasDuckingBackupToSave = true;
                        }
                    }

                    using (var key = Registry.CurrentUser.CreateSubKey(AudioDuckingRegKey))
                    {
                        if (key != null)
                            key.SetValue(AudioDuckingValueName, 3, RegistryValueKind.DWord);
                    }
                }
                catch { }
            }

            if (registerUninstaller)
            {
                using (var key = Registry.CurrentUser.CreateSubKey(UninstallRegKey))
                {
                    if (key != null)
                    {
                        if (createdConfig)
                            key.SetValue("OwnedConfigPath", cfgDest);
                        else if (!string.Equals(key.GetValue("OwnedConfigPath") as string, cfgDest, StringComparison.OrdinalIgnoreCase))
                            key.DeleteValue("OwnedConfigPath", false);
                        if (hasDuckingBackupToSave)
                        {
                            key.SetValue(SavedDuckingExistedValue, prevDuckingExisted ? 1 : 0, RegistryValueKind.DWord);
                            if (prevDuckingExisted)
                                key.SetValue(SavedDuckingValue, prevDuckingPref, RegistryValueKind.DWord);
                            else
                                key.DeleteValue(SavedDuckingValue, false);
                        }
                        key.SetValue("DisplayName", AppName);
                        key.SetValue("DisplayVersion", AppVersion);
                        key.SetValue("Publisher", "SmartDuck");
                        key.SetValue("DisplayIcon", icoPath);
                        key.SetValue("InstallLocation", installDir);
                        key.SetValue("UninstallString", "\"" + uninstallerExe + "\" --uninstall");
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    }
                }
            }
        }

        public static void RunUninstall(bool silent)
        {
            if (!silent)
            {
                var res = MessageBox.Show(
                    "Remove SmartDuck and its shortcuts from this computer?",
                    "Uninstall SmartDuck",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (res != DialogResult.Yes) return;
            }

            StopRunningSmartDuck();

            string installDir = null;
            string ownedConfigPath = null;
            object savedExistedObj = null;
            object savedPrefObj = null;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(UninstallRegKey))
                {
                    if (key != null)
                    {
                        installDir = key.GetValue("InstallLocation") as string;
                        ownedConfigPath = key.GetValue("OwnedConfigPath") as string;
                        savedExistedObj = key.GetValue(SavedDuckingExistedValue);
                        savedPrefObj = key.GetValue(SavedDuckingValue);
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(installDir))
            {
                installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
            }

            TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "SmartDuck.lnk"));
            TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "SmartDuck.lnk"));

            RestoreWindowsDuckingPreference(savedExistedObj, savedPrefObj);

            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRegKey, false); } catch { }

            bool installFolderExists = Directory.Exists(installDir);
            if (installFolderExists)
            {
                TryDelete(Path.Combine(installDir, "SmartDuck.exe"));
                TryDelete(Path.Combine(installDir, "SmartDuck.ico"));
                TryDelete(Path.Combine(installDir, "SmartDuck-LICENSE.txt"));
                string cfgDest = Path.GetFullPath(Path.Combine(installDir, "config.json"));
                if (string.Equals(cfgDest, ownedConfigPath, StringComparison.OrdinalIgnoreCase))
                    TryDelete(cfgDest);
            }

            if (!silent)
            {
                MessageBox.Show("SmartDuck has been uninstalled.", "Uninstall SmartDuck", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }

            if (installFolderExists)
            {
                try
                {
                    using (Process.Start(CreateUninstallerCleanup(installDir))) { }
                }
                catch { }
            }
        }

        private static void RestoreWindowsDuckingPreference(object savedExistedObj, object savedPrefObj)
        {
            if (!(savedExistedObj is int)) return;
            try
            {
                int existed = (int)savedExistedObj;
                if (existed == 1 && savedPrefObj is int)
                {
                    using (var key = Registry.CurrentUser.CreateSubKey(AudioDuckingRegKey))
                    {
                        if (key != null)
                            key.SetValue(AudioDuckingValueName, (int)savedPrefObj, RegistryValueKind.DWord);
                    }
                }
                else if (existed == 0)
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(AudioDuckingRegKey, true))
                    {
                        if (key != null)
                            key.DeleteValue(AudioDuckingValueName, false);
                    }
                }
            }
            catch { }
        }

        private static ProcessStartInfo CreateUninstallerCleanup(string installDir)
        {
            var cleanup = new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                "/d /v:off /c ping 127.0.0.1 -n 2 >nul & " +
                "if not exist \"%SMARTDUCK_SETUP_FILE%\\\" del /q \"%SMARTDUCK_SETUP_FILE%\" 2>nul & " +
                "rd \"%SMARTDUCK_INSTALL_DIR%\" 2>nul")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Environment.SystemDirectory
            };
            cleanup.EnvironmentVariables["SMARTDUCK_SETUP_FILE"] = Path.GetFullPath(Path.Combine(installDir, "SmartDuck-Setup.exe"));
            cleanup.EnvironmentVariables["SMARTDUCK_INSTALL_DIR"] = Path.GetFullPath(installDir);
            return cleanup;
        }

        private static void StopRunningSmartDuck()
        {
            foreach (var p in Process.GetProcessesByName("SmartDuck"))
            {
                try
                {
                    if (!p.CloseMainWindow() || !p.WaitForExit(1200))
                        p.Kill();
                }
                catch { }
                finally { p.Dispose(); }
            }
            Thread.Sleep(250);
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        private static void ExtractResource(string resName, string destPath, FileMode mode = FileMode.Create)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream(resName))
            {
                if (s == null)
                    throw new InvalidOperationException("Missing embedded resource: " + resName);
                using (var fs = new FileStream(destPath, mode, FileAccess.Write, FileShare.None))
                {
                    s.CopyTo(fs);
                }
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool uninstall = false;
            bool silent = false;
            string customDir = null;

            foreach (string arg in args)
            {
                if (string.Equals(arg, "--uninstall", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(arg, "/uninstall", StringComparison.OrdinalIgnoreCase))
                    uninstall = true;
                else if (string.Equals(arg, "--silent", StringComparison.OrdinalIgnoreCase))
                    silent = true;
                else if (arg.StartsWith("--install-dir=", StringComparison.OrdinalIgnoreCase))
                    customDir = arg.Substring("--install-dir=".Length);
            }

            if (uninstall)
            {
                SetupForm.RunUninstall(silent);
                return;
            }

            if (silent && !string.IsNullOrEmpty(customDir))
            {
                SetupForm.InstallFiles(customDir, false, false, false, false);
                return;
            }

            Application.Run(new SetupForm());
        }
    }
}
