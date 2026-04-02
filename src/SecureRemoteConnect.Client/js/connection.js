import { MSG, getMessageType, serializeAuthToken, serializePing, parseAuthResult,
         parseFullFrame, parseDirtyRect, parseCursorPos, parseMonitorList,
         parseClipboard, parsePingTimestamp } from './protocol.js';

export class Connection {
    constructor(onFrame, onDirtyRect, onCursor, onMonitorList, onClipboard, onStatus) {
        this.ws = null;
        this.token = null;
        this.onFrame = onFrame;
        this.onDirtyRect = onDirtyRect;
        this.onCursor = onCursor;
        this.onMonitorList = onMonitorList;
        this.onClipboard = onClipboard;
        this.onStatus = onStatus;
        this.connected = false;
        this.authenticated = false;
        this.reconnectTimer = null;
        this.pingInterval = null;
        this.lastPingSent = 0;
        this.latency = 0;
    }

    async login(password) {
        const protocol = window.location.protocol === 'https:' ? 'https:' : 'http:';
        const response = await fetch(`${protocol}//${window.location.host}/api/auth/login`, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ password })
        });

        const data = await response.json();
        if (!response.ok) {
            throw new Error(data.error || 'Authentication failed');
        }

        this.token = data.token;
        return this.token;
    }

    connect(token) {
        if (this.ws) {
            this.ws.close();
        }

        this.token = token || this.token;
        this.onStatus('connecting', 'Connecting...');

        const wsProtocol = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
        this.ws = new WebSocket(`${wsProtocol}//${window.location.host}/ws`);
        this.ws.binaryType = 'arraybuffer';

        this.ws.onopen = () => {
            this.connected = true;
            this.onStatus('connecting', 'Authenticating...');
            // Send auth token as first message
            this.ws.send(serializeAuthToken(this.token));
        };

        this.ws.onmessage = (event) => {
            this.handleMessage(event.data);
        };

        this.ws.onclose = (event) => {
            this.connected = false;
            this.authenticated = false;
            this.stopPing();
            this.onStatus('disconnected', `Disconnected (${event.code})`);

            // Auto-reconnect if we were authenticated (not a deliberate disconnect)
            if (event.code !== 1000 && this.token) {
                this.scheduleReconnect();
            }
        };

        this.ws.onerror = () => {
            this.onStatus('disconnected', 'Connection error');
        };
    }

    handleMessage(data) {
        const type = getMessageType(data);

        switch (type) {
            case MSG.AUTH_RESULT: {
                const result = parseAuthResult(data);
                if (result.success) {
                    this.authenticated = true;
                    this.onStatus('connected', 'Connected');
                    this.startPing();
                } else {
                    this.onStatus('disconnected', 'Authentication rejected');
                    this.ws.close(1000);
                    this.token = null;
                }
                break;
            }
            case MSG.FULL_FRAME: {
                const frame = parseFullFrame(data);
                this.onFrame(frame);
                break;
            }
            case MSG.DIRTY_RECT: {
                const rect = parseDirtyRect(data);
                this.onDirtyRect(rect);
                break;
            }
            case MSG.CURSOR_POS: {
                const cursor = parseCursorPos(data);
                this.onCursor(cursor);
                break;
            }
            case MSG.MONITOR_LIST: {
                const monitors = parseMonitorList(data);
                this.onMonitorList(monitors);
                break;
            }
            case MSG.CLIPBOARD: {
                const text = parseClipboard(data);
                this.onClipboard(text);
                break;
            }
            case MSG.PING: {
                // Pong - calculate latency
                const sentTime = parsePingTimestamp(data);
                this.latency = Math.round(performance.now() - sentTime);
                break;
            }
        }
    }

    send(data) {
        if (this.ws && this.ws.readyState === WebSocket.OPEN) {
            this.ws.send(data);
        }
    }

    startPing() {
        this.pingInterval = setInterval(() => {
            if (this.ws && this.ws.readyState === WebSocket.OPEN) {
                this.send(serializePing());
            }
        }, 2000);
    }

    stopPing() {
        if (this.pingInterval) {
            clearInterval(this.pingInterval);
            this.pingInterval = null;
        }
    }

    scheduleReconnect() {
        if (this.reconnectTimer) return;
        this.onStatus('connecting', 'Reconnecting in 3s...');
        this.reconnectTimer = setTimeout(() => {
            this.reconnectTimer = null;
            if (this.token) {
                this.connect(this.token);
            }
        }, 3000);
    }

    disconnect() {
        this.token = null;
        this.stopPing();
        if (this.reconnectTimer) {
            clearTimeout(this.reconnectTimer);
            this.reconnectTimer = null;
        }
        if (this.ws) {
            this.ws.close(1000);
            this.ws = null;
        }
        this.connected = false;
        this.authenticated = false;
        this.onStatus('disconnected', 'Disconnected');
    }

    getLatency() {
        return this.latency;
    }

    isConnected() {
        return this.connected && this.authenticated;
    }
}
