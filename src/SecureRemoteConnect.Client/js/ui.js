import { serializeMonitorSelect, serializeClipboardData } from './protocol.js';

export class UI {
    constructor(connection, renderer, inputHandler) {
        this.connection = connection;
        this.renderer = renderer;
        this.inputHandler = inputHandler;
        this.token = null;
        this.initElements();
        this.bindEvents();
        this.startStatusUpdates();
    }

    initElements() {
        this.loginPanel = document.getElementById('login-panel');
        this.desktopView = document.getElementById('desktop-view');
        this.passwordInput = document.getElementById('password');
        this.loginBtn = document.getElementById('login-btn');
        this.loginError = document.getElementById('login-error');
        this.setupSection = document.getElementById('setup-section');
        this.loginSection = document.getElementById('login-section');
        this.setupPassword = document.getElementById('setup-password');
        this.setupConfirm = document.getElementById('setup-confirm');
        this.setupBtn = document.getElementById('setup-btn');
        this.setupError = document.getElementById('setup-error');
        this.statusIndicator = document.getElementById('status-indicator');
        this.statusText = document.getElementById('status-text');
        this.latencyDisplay = document.getElementById('latency-display');
        this.fpsDisplay = document.getElementById('fps-display');
        this.resolutionDisplay = document.getElementById('resolution-display');
        this.monitorSelect = document.getElementById('monitor-select');
        this.specialKeysBar = document.getElementById('special-keys');
        this.clipboardPanel = document.getElementById('clipboard-panel');
        this.clipboardText = document.getElementById('clipboard-text');
        this.fileTransferPanel = document.getElementById('file-transfer-panel');
    }

    bindEvents() {
        // Login
        this.loginBtn.addEventListener('click', () => this.doLogin());
        this.passwordInput.addEventListener('keydown', (e) => {
            if (e.key === 'Enter') this.doLogin();
        });

        // Setup
        this.setupBtn.addEventListener('click', () => this.doSetup());

        // Disconnect
        document.getElementById('btn-disconnect').addEventListener('click', () => {
            this.connection.disconnect();
            this.inputHandler.disable();
            this.showLogin();
        });

        // Fullscreen
        document.getElementById('btn-fullscreen').addEventListener('click', () => {
            if (document.fullscreenElement) {
                document.exitFullscreen();
            } else {
                this.desktopView.requestFullscreen();
            }
        });

        // Fit/Native toggle
        const fitBtn = document.getElementById('btn-fit');
        fitBtn.addEventListener('click', () => {
            const newFit = !this.renderer.fitMode;
            this.renderer.setFitMode(newFit);
            fitBtn.textContent = newFit ? 'Fit' : 'Native';
            fitBtn.classList.toggle('active', newFit);
        });

        // Special keys toggle
        document.getElementById('btn-keys').addEventListener('click', () => {
            const bar = this.specialKeysBar;
            bar.style.display = bar.style.display === 'none' ? 'flex' : 'none';
        });

        // Special key buttons
        this.specialKeysBar.querySelectorAll('button[data-keys]').forEach(btn => {
            btn.addEventListener('click', () => {
                this.inputHandler.sendSpecialKeys(btn.dataset.keys);
            });
        });

        // Monitor selection
        this.monitorSelect.addEventListener('change', () => {
            const idx = parseInt(this.monitorSelect.value);
            this.connection.send(serializeMonitorSelect(idx));
        });

        // Clipboard
        document.getElementById('btn-clipboard').addEventListener('click', () => {
            this.clipboardPanel.style.display =
                this.clipboardPanel.style.display === 'none' ? 'block' : 'none';
        });
        document.getElementById('close-clipboard').addEventListener('click', () => {
            this.clipboardPanel.style.display = 'none';
        });
        document.getElementById('btn-send-clipboard').addEventListener('click', () => {
            const text = this.clipboardText.value;
            if (text) {
                this.connection.send(serializeClipboardData(text));
            }
        });
        document.getElementById('btn-paste-local').addEventListener('click', async () => {
            try {
                const text = this.clipboardText.value;
                if (text) {
                    await navigator.clipboard.writeText(text);
                }
            } catch {
                // Clipboard API may be blocked
            }
        });

        // File transfer
        document.getElementById('btn-file-transfer').addEventListener('click', () => {
            this.fileTransferPanel.style.display =
                this.fileTransferPanel.style.display === 'none' ? 'block' : 'none';
        });
        document.getElementById('close-file-transfer').addEventListener('click', () => {
            this.fileTransferPanel.style.display = 'none';
        });
        document.getElementById('btn-upload').addEventListener('click', () => this.doUpload());
        document.getElementById('btn-download').addEventListener('click', () => this.doDownload());
    }

    async doLogin() {
        const password = this.passwordInput.value;
        if (!password) {
            this.loginError.textContent = 'Password is required';
            return;
        }

        this.loginBtn.disabled = true;
        this.loginError.textContent = '';

        try {
            const token = await this.connection.login(password);
            this.token = token;
            this.connection.connect(token);
            this.showDesktop();
        } catch (err) {
            this.loginError.textContent = err.message;
        } finally {
            this.loginBtn.disabled = false;
        }
    }

    async doSetup() {
        const password = this.setupPassword.value;
        const confirm = this.setupConfirm.value;

        if (password.length < 8) {
            this.setupError.textContent = 'Password must be at least 8 characters';
            return;
        }
        if (password !== confirm) {
            this.setupError.textContent = 'Passwords do not match';
            return;
        }

        this.setupBtn.disabled = true;
        this.setupError.textContent = '';

        try {
            const response = await fetch('/api/auth/setup', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ password })
            });
            const data = await response.json();
            if (response.ok) {
                this.setupSection.style.display = 'none';
                this.loginSection.style.display = 'block';
                this.loginError.textContent = 'Password set! Service restart required. Then log in.';
                this.loginError.style.color = '#2ecc71';
            } else {
                this.setupError.textContent = data.error;
            }
        } catch {
            this.setupError.textContent = 'Connection error';
        } finally {
            this.setupBtn.disabled = false;
        }
    }

    async doUpload() {
        const fileInput = document.getElementById('file-upload-input');
        const targetDir = document.getElementById('upload-target-dir').value;
        const statusEl = document.getElementById('upload-status');

        if (!fileInput.files.length) {
            statusEl.textContent = 'Select a file first';
            return;
        }

        const formData = new FormData();
        formData.append('file', fileInput.files[0]);
        formData.append('directory', targetDir);

        statusEl.textContent = 'Uploading...';

        try {
            const response = await fetch('/api/files/upload', {
                method: 'POST',
                headers: { 'Authorization': `Bearer ${this.token}` },
                body: formData
            });
            const data = await response.json();
            if (response.ok) {
                statusEl.textContent = `Uploaded to ${data.path} (${data.size} bytes)`;
            } else {
                statusEl.textContent = `Error: ${data.error}`;
            }
        } catch {
            statusEl.textContent = 'Upload failed';
        }
    }

    doDownload() {
        const path = document.getElementById('download-path').value;
        if (!path) return;
        window.open(`/api/files/download?path=${encodeURIComponent(path)}&token=${encodeURIComponent(this.token)}`, '_blank');
    }

    showDesktop() {
        this.loginPanel.style.display = 'none';
        this.desktopView.style.display = 'block';
        this.inputHandler.enable();
        this.passwordInput.value = '';
    }

    showLogin() {
        this.loginPanel.style.display = 'flex';
        this.desktopView.style.display = 'none';
        this.passwordInput.focus();
    }

    updateStatus(state, text) {
        this.statusIndicator.className = `status-dot ${state}`;
        this.statusText.textContent = text;
    }

    updateMonitorList(monitors) {
        this.monitorSelect.innerHTML = '';
        monitors.forEach((m, i) => {
            const opt = document.createElement('option');
            opt.value = i;
            opt.textContent = `${m.name} (${m.width}x${m.height})`;
            this.monitorSelect.appendChild(opt);
        });
    }

    updateClipboard(text) {
        this.clipboardText.value = text;
    }

    startStatusUpdates() {
        setInterval(() => {
            if (this.connection.isConnected()) {
                this.latencyDisplay.textContent = `${this.connection.getLatency()}ms`;
                this.fpsDisplay.textContent = `${this.renderer.getFps()} FPS`;
                this.resolutionDisplay.textContent = this.renderer.getResolution();
            }
        }, 500);
    }
}
