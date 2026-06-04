class ProfileCanvas {
    constructor(canvasId) {
        this.canvas = document.getElementById(canvasId);
        this.ctx = this.canvas.getContext('2d');
        this.points = [];
        this.currentValues = {};
        this.selectedPoint = null;
        this.onPointClick = null;
        this.highlightedAreas = [];
        this.animationFrameId = null;
        this.isRunning = false;
        this.cavitationState = { isActive: false, intensity: 0, bubbles: [] };

        this.canvas.addEventListener('click', (e) => this.handleClick(e));
        this.canvas.addEventListener('mousemove', (e) => this.handleMouseMove(e));
    }

    setPoints(points) {
        this.points = points;
    }

    setCurrentValues(values) {
        values.forEach(v => {
            this.currentValues[v.pointId] = v;
        });
    }

    setHighlightedAreas(areas) {
        this.highlightedAreas = areas;
    }

    setCavitationState(state) {
        this.cavitationState = state;
        if (state && state.isActive) {
            this.initBubbles();
        } else {
            this.cavitationState.bubbles = [];
        }
    }

    initBubbles() {
        const intensity = this.cavitationState.intensity || 1;
        const bubbleCount = Math.min(30 + intensity * 10, 60);
        this.cavitationState.bubbles = [];
        for (let i = 0; i < bubbleCount; i++) {
            this.cavitationState.bubbles.push(this.createBubble());
        }
    }

    createBubble() {
        const centerX = 400;
        return {
            x: centerX + (Math.random() - 0.5) * 100,
            y: 420 + Math.random() * 20,
            radius: 2 + Math.random() * 4,
            speedY: 0.5 + Math.random() * 1.5,
            speedX: (Math.random() - 0.5) * 0.3,
            alpha: 0.3 + Math.random() * 0.4,
            wobblePhase: Math.random() * Math.PI * 2,
            wobbleSpeed: 0.05 + Math.random() * 0.05
        };
    }

    updateBubbles() {
        if (!this.cavitationState.isActive || !this.cavitationState.bubbles) return;

        this.cavitationState.bubbles.forEach((bubble, i) => {
            bubble.wobblePhase += bubble.wobbleSpeed;
            bubble.x += bubble.speedX + Math.sin(bubble.wobblePhase) * 0.5;
            bubble.y -= bubble.speedY;
            bubble.alpha -= 0.003;

            if (bubble.y < 350 || bubble.alpha <= 0 || bubble.radius < 0.5) {
                this.cavitationState.bubbles[i] = this.createBubble();
            }
        });
    }

    drawBubbleCloud() {
        if (!this.cavitationState.isActive) return;

        const ctx = this.ctx;
        const centerX = 400;
        const centerY = 380;

        const intensity = this.cavitationState.intensity || 1;
        const gradient = ctx.createRadialGradient(centerX, centerY, 20, centerX, centerY, 120);
        gradient.addColorStop(0, `rgba(0, 200, 255, ${0.3 * intensity})`);
        gradient.addColorStop(0.5, `rgba(100, 220, 255, ${0.15 * intensity})`);
        gradient.addColorStop(1, 'rgba(0, 100, 200, 0)');

        ctx.fillStyle = gradient;
        ctx.beginPath();
        ctx.ellipse(centerX, centerY + 30, 100, 60, 0, 0, Math.PI * 2);
        ctx.fill();

        this.cavitationState.bubbles.forEach(bubble => {
            const bubbleGradient = ctx.createRadialGradient(
                bubble.x, bubble.y, 0,
                bubble.x, bubble.y, bubble.radius
            );
            bubbleGradient.addColorStop(0, `rgba(255, 255, 255, ${bubble.alpha * 0.8})`);
            bubbleGradient.addColorStop(0.5, `rgba(200, 240, 255, ${bubble.alpha * 0.4})`);
            bubbleGradient.addColorStop(1, `rgba(100, 200, 255, 0)`);

            ctx.fillStyle = bubbleGradient;
            ctx.beginPath();
            ctx.arc(bubble.x, bubble.y, bubble.radius, 0, Math.PI * 2);
            ctx.fill();

            ctx.strokeStyle = `rgba(255, 255, 255, ${bubble.alpha * 0.6})`;
            ctx.lineWidth = 1;
            ctx.beginPath();
            ctx.arc(bubble.x, bubble.y, bubble.radius, 0, Math.PI * 2);
            ctx.stroke();
        });

        ctx.fillStyle = `rgba(255, 100, 100, ${Math.min(0.9, intensity * 0.2)})`;
        ctx.font = 'bold 14px Arial';
        ctx.textAlign = 'center';
        const levelNames = ['无', '轻微', '中度', '严重', '危急'];
        const levelIndex = Math.min(Math.floor(intensity * 5), 4);
        ctx.fillText(`⚠ 空化: ${levelNames[levelIndex]} (强度: ${intensity.toFixed(2)})`, centerX, 490);
    }

    getPointColor(deviationPercent) {
        if (deviationPercent >= 0.10) return '#ff4444';
        if (deviationPercent >= 0.05) return '#ffaa00';
        return '#00ff88';
    }

    startAnimation() {
        if (this.isRunning) return;
        this.isRunning = true;
        this.animate();
    }

    stopAnimation() {
        this.isRunning = false;
        if (this.animationFrameId) {
            cancelAnimationFrame(this.animationFrameId);
        }
    }

    animate() {
        if (!this.isRunning) return;
        this.updateBubbles();
        this.draw();
        this.animationFrameId = requestAnimationFrame(() => this.animate());
    }

    draw() {
        this.ctx.clearRect(0, 0, this.canvas.width, this.canvas.height);
        
        this.drawBackground();
        this.drawHighlightedAreas();
        this.drawUnitStructure();
        this.drawBubbleCloud();
        this.drawMeasurementPoints();
    }

    drawBackground() {
        const gradient = this.ctx.createLinearGradient(0, 0, 0, this.canvas.height);
        gradient.addColorStop(0, '#0a1628');
        gradient.addColorStop(1, '#1a2d4a');
        this.ctx.fillStyle = gradient;
        this.ctx.fillRect(0, 0, this.canvas.width, this.canvas.height);

        this.ctx.strokeStyle = 'rgba(0, 212, 255, 0.1)';
        this.ctx.lineWidth = 1;
        for (let x = 0; x < this.canvas.width; x += 40) {
            this.ctx.beginPath();
            this.ctx.moveTo(x, 0);
            this.ctx.lineTo(x, this.canvas.height);
            this.ctx.stroke();
        }
        for (let y = 0; y < this.canvas.height; y += 40) {
            this.ctx.beginPath();
            this.ctx.moveTo(0, y);
            this.ctx.lineTo(this.canvas.width, y);
            this.ctx.stroke();
        }
    }

    drawHighlightedAreas() {
        this.highlightedAreas.forEach(area => {
            this.ctx.fillStyle = 'rgba(255, 0, 0, 0.2)';
            this.ctx.strokeStyle = '#ff0000';
            this.ctx.lineWidth = 2;
            this.ctx.fillRect(area.x, area.y, area.width, area.height);
            this.ctx.strokeRect(area.x, area.y, area.width, area.height);
        });
    }

    drawUnitStructure() {
        const centerX = 400;
        const centerY = 250;

        this.ctx.strokeStyle = '#00d4ff';
        this.ctx.fillStyle = 'rgba(0, 212, 255, 0.1)';
        this.ctx.lineWidth = 3;

        this.ctx.beginPath();
        this.ctx.moveTo(200, 100);
        this.ctx.quadraticCurveTo(250, 60, 300, 80);
        this.ctx.lineTo(350, 120);
        this.ctx.quadraticCurveTo(centerX, 90, 450, 120);
        this.ctx.lineTo(500, 80);
        this.ctx.quadraticCurveTo(550, 60, 600, 100);
        this.ctx.lineTo(600, 150);
        this.ctx.lineTo(200, 150);
        this.ctx.closePath();
        this.ctx.fill();
        this.ctx.stroke();

        this.ctx.fillStyle = 'rgba(0, 212, 255, 0.05)';
        this.ctx.beginPath();
        this.ctx.rect(300, 150, 200, 80);
        this.ctx.fill();
        this.ctx.stroke();

        this.ctx.beginPath();
        this.ctx.ellipse(centerX, 230, 80, 50, 0, 0, Math.PI * 2);
        this.ctx.fill();
        this.ctx.stroke();

        this.ctx.beginPath();
        this.ctx.rect(centerX - 15, 230, 30, 100);
        this.ctx.fill();
        this.ctx.stroke();

        this.ctx.strokeStyle = '#00ff88';
        this.ctx.fillStyle = 'rgba(0, 255, 136, 0.1)';
        this.ctx.beginPath();
        this.ctx.moveTo(300, 330);
        this.ctx.quadraticCurveTo(centerX, 400, 500, 330);
        this.ctx.lineTo(500, 400);
        this.ctx.quadraticCurveTo(centerX, 470, 300, 400);
        this.ctx.closePath();
        this.ctx.fill();
        this.ctx.stroke();

        this.ctx.fillStyle = '#00d4ff';
        this.ctx.font = '12px Arial';
        this.ctx.textAlign = 'center';
        this.ctx.fillText('蜗壳 (Spiral Case)', centerX, 115);
        this.ctx.fillText('发电机', centerX, 195);
        this.ctx.fillText('水轮机', centerX, 235);
        this.ctx.fillText('主轴', centerX, 300);
        this.ctx.fillStyle = '#00ff88';
        this.ctx.fillText('尾水管 (Draft Tube)', centerX, 385);

        this.drawWaterFlow();
    }

    drawWaterFlow() {
        const time = Date.now() / 1000;
        this.ctx.strokeStyle = 'rgba(0, 255, 255, 0.4)';
        this.ctx.lineWidth = 2;

        for (let i = 0; i < 5; i++) {
            const offset = ((time * 50 + i * 80) % 200);
            const y = 350 + offset * 0.2;
            
            this.ctx.beginPath();
            this.ctx.moveTo(380 + i * 10, 330);
            this.ctx.lineTo(380 + i * 10 + 10, y);
            this.ctx.stroke();
        }
    }

    drawMeasurementPoints() {
        this.points.forEach(point => {
            const x = point.positionX * 1.5 + 100;
            const y = point.positionY * 1.1 + 30;
            const value = this.currentValues[point.id];
            const deviation = value ? value.deviationPercent : 0;
            const color = this.getPointColor(deviation);
            const isSelected = this.selectedPoint === point.id;

            this.ctx.beginPath();
            this.ctx.arc(x, y, isSelected ? 12 : 8, 0, Math.PI * 2);
            this.ctx.fillStyle = color;
            this.ctx.fill();
            this.ctx.strokeStyle = '#ffffff';
            this.ctx.lineWidth = isSelected ? 3 : 1;
            this.ctx.stroke();

            if (isSelected) {
                this.ctx.beginPath();
                this.ctx.arc(x, y, 16, 0, Math.PI * 2);
                this.ctx.strokeStyle = color;
                this.ctx.lineWidth = 2;
                this.ctx.setLineDash([5, 5]);
                this.ctx.stroke();
                this.ctx.setLineDash([]);
            }

            if (value) {
                this.ctx.fillStyle = '#ffffff';
                this.ctx.font = '10px Arial';
                this.ctx.textAlign = 'center';
                this.ctx.fillText(value.value.toFixed(2), x, y + 25);
            }
        });
    }

    handleClick(e) {
        const rect = this.canvas.getBoundingClientRect();
        const x = e.clientX - rect.left;
        const y = e.clientY - rect.top;

        for (const point of this.points) {
            const px = point.positionX * 1.5 + 100;
            const py = point.positionY * 1.1 + 30;
            const distance = Math.sqrt((x - px) ** 2 + (y - py) ** 2);

            if (distance < 15) {
                this.selectedPoint = point.id;
                if (this.onPointClick) {
                    this.onPointClick(point);
                }
                this.draw();
                return;
            }
        }

        this.selectedPoint = null;
        this.draw();
    }

    handleMouseMove(e) {
        const rect = this.canvas.getBoundingClientRect();
        const x = e.clientX - rect.left;
        const y = e.clientY - rect.top;

        let hovering = false;
        for (const point of this.points) {
            const px = point.positionX * 1.5 + 100;
            const py = point.positionY * 1.1 + 30;
            const distance = Math.sqrt((x - px) ** 2 + (y - py) ** 2);

            if (distance < 15) {
                hovering = true;
                break;
            }
        }

        this.canvas.style.cursor = hovering ? 'pointer' : 'default';
    }

    clearSelection() {
        this.selectedPoint = null;
        this.draw();
    }

    destroy() {
        this.stopAnimation();
        this.canvas.removeEventListener('click', this.handleClick);
        this.canvas.removeEventListener('mousemove', this.handleMouseMove);
    }
}
