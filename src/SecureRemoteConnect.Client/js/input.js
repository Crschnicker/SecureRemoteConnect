import { INPUT_TYPE, serializeInput } from './protocol.js';

// JavaScript key code to Windows Virtual Key code mapping
const JS_TO_VK = {
    // Letters A-Z (same codes: 65-90)
    // Digits 0-9 (same codes: 48-57)
    // F-keys
    112: 0x70, 113: 0x71, 114: 0x72, 115: 0x73, 116: 0x74, 117: 0x75,
    118: 0x76, 119: 0x77, 120: 0x78, 121: 0x79, 122: 0x7A, 123: 0x7B,
    // Navigation
    37: 0x25, // ArrowLeft
    38: 0x26, // ArrowUp
    39: 0x27, // ArrowRight
    40: 0x28, // ArrowDown
    // Editing
    8: 0x08,  // Backspace
    9: 0x09,  // Tab
    13: 0x0D, // Enter
    27: 0x1B, // Escape
    32: 0x20, // Space
    46: 0x2E, // Delete
    45: 0x2D, // Insert
    36: 0x24, // Home
    35: 0x23, // End
    33: 0x21, // PageUp
    34: 0x22, // PageDown
    // Modifiers
    16: 0x10, // Shift
    17: 0x11, // Control
    18: 0x12, // Alt
    20: 0x14, // CapsLock
    91: 0x5B, // Windows/Meta left
    92: 0x5C, // Windows/Meta right
    144: 0x90, // NumLock
    145: 0x91, // ScrollLock
    // Punctuation
    186: 0xBA, // ;:
    187: 0xBB, // =+
    188: 0xBC, // ,<
    189: 0xBD, // -_
    190: 0xBE, // .>
    191: 0xBF, // /?
    192: 0xC0, // `~
    219: 0xDB, // [{
    220: 0xDC, // \|
    221: 0xDD, // ]}
    222: 0xDE, // '"
    // Numpad
    96: 0x60, 97: 0x61, 98: 0x62, 99: 0x63, 100: 0x64,
    101: 0x65, 102: 0x66, 103: 0x67, 104: 0x68, 105: 0x69,
    106: 0x6A, // Multiply
    107: 0x6B, // Add
    109: 0x6D, // Subtract
    110: 0x6E, // Decimal
    111: 0x6F, // Divide
    // Special
    44: 0x2C,  // PrintScreen
    19: 0x13,  // Pause
};

// Map KeyboardEvent.code to VK for physical key layout
const CODE_TO_VK = {
    'KeyA': 0x41, 'KeyB': 0x42, 'KeyC': 0x43, 'KeyD': 0x44, 'KeyE': 0x45,
    'KeyF': 0x46, 'KeyG': 0x47, 'KeyH': 0x48, 'KeyI': 0x49, 'KeyJ': 0x4A,
    'KeyK': 0x4B, 'KeyL': 0x4C, 'KeyM': 0x4D, 'KeyN': 0x4E, 'KeyO': 0x4F,
    'KeyP': 0x50, 'KeyQ': 0x51, 'KeyR': 0x52, 'KeyS': 0x53, 'KeyT': 0x54,
    'KeyU': 0x55, 'KeyV': 0x56, 'KeyW': 0x57, 'KeyX': 0x58, 'KeyY': 0x59,
    'KeyZ': 0x5A,
    'Digit0': 0x30, 'Digit1': 0x31, 'Digit2': 0x32, 'Digit3': 0x33,
    'Digit4': 0x34, 'Digit5': 0x35, 'Digit6': 0x36, 'Digit7': 0x37,
    'Digit8': 0x38, 'Digit9': 0x39,
    'F1': 0x70, 'F2': 0x71, 'F3': 0x72, 'F4': 0x73, 'F5': 0x74, 'F6': 0x75,
    'F7': 0x76, 'F8': 0x77, 'F9': 0x78, 'F10': 0x79, 'F11': 0x7A, 'F12': 0x7B,
    'ArrowLeft': 0x25, 'ArrowUp': 0x26, 'ArrowRight': 0x27, 'ArrowDown': 0x28,
    'Backspace': 0x08, 'Tab': 0x09, 'Enter': 0x0D, 'Escape': 0x1B,
    'Space': 0x20, 'Delete': 0x2E, 'Insert': 0x2D,
    'Home': 0x24, 'End': 0x23, 'PageUp': 0x21, 'PageDown': 0x22,
    'ShiftLeft': 0x10, 'ShiftRight': 0x10, 'ControlLeft': 0x11, 'ControlRight': 0x11,
    'AltLeft': 0x12, 'AltRight': 0x12, 'MetaLeft': 0x5B, 'MetaRight': 0x5C,
    'CapsLock': 0x14, 'NumLock': 0x90, 'ScrollLock': 0x91,
    'PrintScreen': 0x2C, 'Pause': 0x13,
    'Semicolon': 0xBA, 'Equal': 0xBB, 'Comma': 0xBC, 'Minus': 0xBD,
    'Period': 0xBE, 'Slash': 0xBF, 'Backquote': 0xC0,
    'BracketLeft': 0xDB, 'Backslash': 0xDC, 'BracketRight': 0xDD, 'Quote': 0xDE,
    'Numpad0': 0x60, 'Numpad1': 0x61, 'Numpad2': 0x62, 'Numpad3': 0x63,
    'Numpad4': 0x64, 'Numpad5': 0x65, 'Numpad6': 0x66, 'Numpad7': 0x67,
    'Numpad8': 0x68, 'Numpad9': 0x69,
    'NumpadMultiply': 0x6A, 'NumpadAdd': 0x6B, 'NumpadSubtract': 0x6D,
    'NumpadDecimal': 0x6E, 'NumpadDivide': 0x6F, 'NumpadEnter': 0x0D,
    'ContextMenu': 0x5D,
};

export class InputHandler {
    constructor(canvas, renderer, sendFn) {
        this.canvas = canvas;
        this.renderer = renderer;
        this.send = sendFn;
        this.lastMouseMove = 0;
        this.mouseThrottleMs = 16; // ~60 events/sec
        this.enabled = false;
    }

    enable() {
        if (this.enabled) return;
        this.enabled = true;

        // Mouse events
        this.canvas.addEventListener('mousemove', this._onMouseMove = (e) => {
            const now = performance.now();
            if (now - this.lastMouseMove < this.mouseThrottleMs) return;
            this.lastMouseMove = now;

            const pos = this.renderer.screenToRemote(e.clientX, e.clientY);
            this.send(serializeInput(INPUT_TYPE.MOUSE_MOVE, pos.x, pos.y, 0, 0, 0));
        });

        this.canvas.addEventListener('mousedown', this._onMouseDown = (e) => {
            e.preventDefault();
            this.canvas.focus();
            const pos = this.renderer.screenToRemote(e.clientX, e.clientY);
            this.send(serializeInput(INPUT_TYPE.MOUSE_DOWN, pos.x, pos.y, e.button, 0, 0));
        });

        this.canvas.addEventListener('mouseup', this._onMouseUp = (e) => {
            e.preventDefault();
            const pos = this.renderer.screenToRemote(e.clientX, e.clientY);
            this.send(serializeInput(INPUT_TYPE.MOUSE_UP, pos.x, pos.y, e.button, 0, 0));
        });

        this.canvas.addEventListener('wheel', this._onWheel = (e) => {
            e.preventDefault();
            const delta = Math.sign(e.deltaY) * -120; // Windows standard wheel delta
            const pos = this.renderer.screenToRemote(e.clientX, e.clientY);
            this.send(serializeInput(INPUT_TYPE.MOUSE_SCROLL, pos.x, pos.y, 0, 0, delta));
        }, { passive: false });

        this.canvas.addEventListener('contextmenu', this._onContext = (e) => {
            e.preventDefault();
        });

        // Keyboard events (on document to capture all keys)
        document.addEventListener('keydown', this._onKeyDown = (e) => {
            if (!this.enabled) return;
            // Don't capture if typing in an input field
            if (e.target.tagName === 'INPUT' || e.target.tagName === 'TEXTAREA') return;

            e.preventDefault();
            const vk = this.mapKey(e);
            if (vk !== null) {
                this.send(serializeInput(INPUT_TYPE.KEY_DOWN, 0, 0, 0, vk, 0));
            }
        });

        document.addEventListener('keyup', this._onKeyUp = (e) => {
            if (!this.enabled) return;
            if (e.target.tagName === 'INPUT' || e.target.tagName === 'TEXTAREA') return;

            e.preventDefault();
            const vk = this.mapKey(e);
            if (vk !== null) {
                this.send(serializeInput(INPUT_TYPE.KEY_UP, 0, 0, 0, vk, 0));
            }
        });

        // Touch support for Chromebook touchscreen
        this.canvas.addEventListener('touchstart', this._onTouchStart = (e) => {
            e.preventDefault();
            const touch = e.touches[0];
            const pos = this.renderer.screenToRemote(touch.clientX, touch.clientY);
            this.send(serializeInput(INPUT_TYPE.MOUSE_MOVE, pos.x, pos.y, 0, 0, 0));
            this.send(serializeInput(INPUT_TYPE.MOUSE_DOWN, pos.x, pos.y, 0, 0, 0));
        }, { passive: false });

        this.canvas.addEventListener('touchmove', this._onTouchMove = (e) => {
            e.preventDefault();
            const touch = e.touches[0];
            const pos = this.renderer.screenToRemote(touch.clientX, touch.clientY);
            this.send(serializeInput(INPUT_TYPE.MOUSE_MOVE, pos.x, pos.y, 0, 0, 0));
        }, { passive: false });

        this.canvas.addEventListener('touchend', this._onTouchEnd = (e) => {
            e.preventDefault();
            if (e.changedTouches.length > 0) {
                const touch = e.changedTouches[0];
                const pos = this.renderer.screenToRemote(touch.clientX, touch.clientY);
                this.send(serializeInput(INPUT_TYPE.MOUSE_UP, pos.x, pos.y, 0, 0, 0));
            }
        }, { passive: false });

        // Make canvas focusable
        this.canvas.tabIndex = 0;
        this.canvas.focus();
    }

    disable() {
        this.enabled = false;
        if (this._onMouseMove) this.canvas.removeEventListener('mousemove', this._onMouseMove);
        if (this._onMouseDown) this.canvas.removeEventListener('mousedown', this._onMouseDown);
        if (this._onMouseUp) this.canvas.removeEventListener('mouseup', this._onMouseUp);
        if (this._onWheel) this.canvas.removeEventListener('wheel', this._onWheel);
        if (this._onContext) this.canvas.removeEventListener('contextmenu', this._onContext);
        if (this._onKeyDown) document.removeEventListener('keydown', this._onKeyDown);
        if (this._onKeyUp) document.removeEventListener('keyup', this._onKeyUp);
        if (this._onTouchStart) this.canvas.removeEventListener('touchstart', this._onTouchStart);
        if (this._onTouchMove) this.canvas.removeEventListener('touchmove', this._onTouchMove);
        if (this._onTouchEnd) this.canvas.removeEventListener('touchend', this._onTouchEnd);
    }

    mapKey(event) {
        // Prefer code-based mapping (physical key)
        if (event.code && CODE_TO_VK[event.code] !== undefined) {
            return CODE_TO_VK[event.code];
        }
        // Fallback to keyCode mapping
        if (JS_TO_VK[event.keyCode] !== undefined) {
            return JS_TO_VK[event.keyCode];
        }
        // For letters and digits, keyCode matches VK
        if (event.keyCode >= 65 && event.keyCode <= 90) return event.keyCode;
        if (event.keyCode >= 48 && event.keyCode <= 57) return event.keyCode;
        return null;
    }

    // Send special key combinations (for the virtual toolbar)
    sendSpecialKeys(keyCombo) {
        const keys = keyCombo.toLowerCase().split('+');
        const vkMap = {
            'ctrl': 0x11, 'alt': 0x12, 'shift': 0x10, 'del': 0x2E, 'delete': 0x2E,
            'win': 0x5B, 'tab': 0x09, 'esc': 0x1B, 'prtsc': 0x2C, 'enter': 0x0D,
            'f1': 0x70, 'f2': 0x71, 'f3': 0x72, 'f4': 0x73, 'f5': 0x74, 'f6': 0x75,
            'f7': 0x76, 'f8': 0x77, 'f9': 0x78, 'f10': 0x79, 'f11': 0x7A, 'f12': 0x7B,
        };

        const vks = keys.map(k => vkMap[k]).filter(v => v !== undefined);

        // Press all keys down
        for (const vk of vks) {
            this.send(serializeInput(INPUT_TYPE.KEY_DOWN, 0, 0, 0, vk, 0));
        }
        // Release in reverse order
        for (const vk of vks.reverse()) {
            this.send(serializeInput(INPUT_TYPE.KEY_UP, 0, 0, 0, vk, 0));
        }
    }
}
