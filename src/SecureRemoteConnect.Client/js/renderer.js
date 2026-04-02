export class Renderer {
    constructor(canvas) {
        this.canvas = canvas;
        this.ctx = canvas.getContext('2d');
        this.remoteWidth = 0;
        this.remoteHeight = 0;
        this.fitMode = true;
        this.frameCount = 0;
        this.lastFpsTime = performance.now();
        this.fps = 0;
    }

    drawFullFrame(frame) {
        const { width, height, jpegData } = frame;
        const blob = new Blob([jpegData], { type: 'image/jpeg' });

        createImageBitmap(blob).then(bmp => {
            if (this.remoteWidth !== width || this.remoteHeight !== height) {
                this.remoteWidth = width;
                this.remoteHeight = height;
                this.canvas.width = width;
                this.canvas.height = height;
                this.updateLayout();
            }
            this.ctx.drawImage(bmp, 0, 0);
            bmp.close();
            this.countFrame();
        }).catch(() => {});
    }

    drawDirtyRect(rect) {
        const { x, y, w, h, jpegData } = rect;
        const blob = new Blob([jpegData], { type: 'image/jpeg' });

        createImageBitmap(blob).then(bmp => {
            this.ctx.drawImage(bmp, x, y, w, h);
            bmp.close();
            this.countFrame();
        }).catch(() => {});
    }

    countFrame() {
        this.frameCount++;
        const now = performance.now();
        const elapsed = now - this.lastFpsTime;
        if (elapsed >= 1000) {
            this.fps = Math.round((this.frameCount * 1000) / elapsed);
            this.frameCount = 0;
            this.lastFpsTime = now;
        }
    }

    setFitMode(fit) {
        this.fitMode = fit;
        this.updateLayout();
    }

    updateLayout() {
        if (this.fitMode) {
            this.canvas.classList.add('fit-mode');
            this.canvas.style.width = '';
            this.canvas.style.height = '';
        } else {
            this.canvas.classList.remove('fit-mode');
            this.canvas.style.width = this.remoteWidth + 'px';
            this.canvas.style.height = this.remoteHeight + 'px';
        }
    }

    // Convert screen coordinates to remote desktop coordinates
    screenToRemote(clientX, clientY) {
        const rect = this.canvas.getBoundingClientRect();
        const scaleX = this.remoteWidth / rect.width;
        const scaleY = this.remoteHeight / rect.height;

        let x, y;
        if (this.fitMode) {
            // Account for aspect ratio letterboxing
            const canvasAspect = this.remoteWidth / this.remoteHeight;
            const viewAspect = rect.width / rect.height;

            let renderW, renderH, offsetX, offsetY;
            if (viewAspect > canvasAspect) {
                renderH = rect.height;
                renderW = renderH * canvasAspect;
                offsetX = (rect.width - renderW) / 2;
                offsetY = 0;
            } else {
                renderW = rect.width;
                renderH = renderW / canvasAspect;
                offsetX = 0;
                offsetY = (rect.height - renderH) / 2;
            }

            x = ((clientX - rect.left - offsetX) / renderW) * 65535;
            y = ((clientY - rect.top - offsetY) / renderH) * 65535;
        } else {
            x = ((clientX - rect.left) * scaleX / this.remoteWidth) * 65535;
            y = ((clientY - rect.top) * scaleY / this.remoteHeight) * 65535;
        }

        return {
            x: Math.max(0, Math.min(65535, Math.round(x))),
            y: Math.max(0, Math.min(65535, Math.round(y)))
        };
    }

    getFps() {
        return this.fps;
    }

    getResolution() {
        return `${this.remoteWidth}x${this.remoteHeight}`;
    }
}
