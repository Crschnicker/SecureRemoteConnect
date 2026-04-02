import { Connection } from './connection.js';
import { Renderer } from './renderer.js';
import { InputHandler } from './input.js';
import { UI } from './ui.js';

// Initialize components
const canvas = document.getElementById('screen');
const renderer = new Renderer(canvas);

const connection = new Connection(
    // onFrame
    (frame) => renderer.drawFullFrame(frame),
    // onDirtyRect
    (rect) => renderer.drawDirtyRect(rect),
    // onCursor
    (cursor) => {
        // Update cursor style based on type
        const cursorTypes = ['default', 'pointer', 'text', 'wait', 'crosshair', 'move',
                           'not-allowed', 'grab', 'grabbing', 'col-resize', 'row-resize'];
        canvas.style.cursor = cursorTypes[cursor.type] || 'default';
    },
    // onMonitorList
    (monitors) => ui.updateMonitorList(monitors),
    // onClipboard
    (text) => ui.updateClipboard(text),
    // onStatus
    (state, text) => ui.updateStatus(state, text)
);

const inputHandler = new InputHandler(
    canvas,
    renderer,
    (data) => connection.send(data)
);

const ui = new UI(connection, renderer, inputHandler);

// Check if password is configured
async function checkSetup() {
    try {
        // Try to access the login endpoint with empty password to check if setup is needed
        const response = await fetch('/api/auth/login', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ password: '' })
        });
        const data = await response.json();
        if (data.error === 'No password configured. Use /api/auth/setup first.') {
            document.getElementById('setup-section').style.display = 'block';
            document.getElementById('login-section').style.display = 'none';
        }
    } catch {
        // Server might not be reachable yet
    }
}

checkSetup();
