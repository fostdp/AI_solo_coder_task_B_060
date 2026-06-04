class GanttChart {
    constructor(canvasId) {
        this.canvas = document.getElementById(canvasId);
        this.ctx = this.canvas.getContext('2d');
        this.tasks = [];
        this.maxTime = 30;
    }

    resize() {
        const rect = this.canvas.parentElement.getBoundingClientRect();
        this.canvas.width = rect.width;
        this.canvas.height = Math.max(180, this.tasks.length * 45 + 80);
    }

    setTasks(tasks) {
        this.tasks = tasks || [];
        if (this.tasks.length > 0) {
            this.maxTime = Math.max(...this.tasks.map(t => t.startTime + t.duration)) * 1.2;
        }
    }

    draw() {
        this.resize();
        const ctx = this.ctx;
        const width = this.canvas.width;
        const height = this.canvas.height;

        ctx.clearRect(0, 0, width, height);

        if (!this.tasks || this.tasks.length === 0) {
            ctx.fillStyle = '#666';
            ctx.font = '12px Arial';
            ctx.textAlign = 'center';
            ctx.fillText('点击"计算最优时序"生成甘特图', width / 2, height / 2);
            return;
        }

        const padding = { top: 40, right: 20, bottom: 40, left: 120 };
        const chartWidth = width - padding.left - padding.right;
        const chartHeight = height - padding.top - padding.bottom;
        const rowHeight = chartHeight / this.tasks.length;

        ctx.strokeStyle = 'rgba(255, 255, 255, 0.1)';
        ctx.lineWidth = 1;
        for (let i = 0; i <= 5; i++) {
            const x = padding.left + (chartWidth / 5) * i;
            ctx.beginPath();
            ctx.moveTo(x, padding.top);
            ctx.lineTo(x, padding.top + chartHeight);
            ctx.stroke();

            const time = (this.maxTime / 5) * i;
            ctx.fillStyle = '#888';
            ctx.font = '10px Arial';
            ctx.textAlign = 'center';
            ctx.fillText(`${time.toFixed(1)}s`, x, padding.top + chartHeight + 20);
        }

        this.tasks.forEach((task, i) => {
            const y = padding.top + i * rowHeight + 5;
            const taskHeight = rowHeight - 10;

            ctx.fillStyle = '#aaa';
            ctx.font = '11px Arial';
            ctx.textAlign = 'right';
            ctx.fillText(task.taskName, padding.left - 10, y + taskHeight / 2 + 4);

            const x = padding.left + (task.startTime / this.maxTime) * chartWidth;
            const barWidth = Math.max(2, (task.duration / this.maxTime) * chartWidth);

            const colors = {
                'BallValve': { fill: '#4a90d9', stroke: '#2d5aa0' },
                'GuideVane': { fill: '#00b894', stroke: '#00a085' },
                'Synchronization': { fill: '#fdcb6e', stroke: '#f39c12' },
                'RampUp': { fill: '#e17055', stroke: '#d35400' },
                'default': { fill: '#6c5ce7', stroke: '#5b4cdb' }
            };
            const color = colors[task.taskType] || colors.default;

            const gradient = ctx.createLinearGradient(x, y, x, y + taskHeight);
            gradient.addColorStop(0, color.fill);
            gradient.addColorStop(1, color.stroke);

            ctx.fillStyle = gradient;
            ctx.strokeStyle = color.stroke;
            ctx.lineWidth = 1;

            ctx.beginPath();
            const radius = 4;
            ctx.moveTo(x + radius, y);
            ctx.lineTo(x + barWidth - radius, y);
            ctx.quadraticCurveTo(x + barWidth, y, x + barWidth, y + radius);
            ctx.lineTo(x + barWidth, y + taskHeight - radius);
            ctx.quadraticCurveTo(x + barWidth, y + taskHeight, x + barWidth - radius, y + taskHeight);
            ctx.lineTo(x + radius, y + taskHeight);
            ctx.quadraticCurveTo(x, y + taskHeight, x, y + taskHeight - radius);
            ctx.lineTo(x, y + radius);
            ctx.quadraticCurveTo(x, y, x + radius, y);
            ctx.closePath();
            ctx.fill();
            ctx.stroke();

            ctx.fillStyle = '#fff';
            ctx.font = 'bold 10px Arial';
            ctx.textAlign = 'center';
            const durationText = `${task.duration.toFixed(1)}s`;
            if (barWidth > 40) {
                ctx.fillText(durationText, x + barWidth / 2, y + taskHeight / 2 + 4);
            } else {
                ctx.fillText(durationText, x + barWidth + 30, y + taskHeight / 2 + 4);
            }

            if (task.isCritical) {
                ctx.strokeStyle = '#ff4444';
                ctx.lineWidth = 2;
                ctx.setLineDash([3, 3]);
                ctx.strokeRect(x - 2, y - 2, barWidth + 4, taskHeight + 4);
                ctx.setLineDash([]);
            }
        });

        ctx.strokeStyle = 'rgba(255, 255, 255, 0.3)';
        ctx.lineWidth = 2;
        ctx.beginPath();
        ctx.moveTo(padding.left, padding.top);
        ctx.lineTo(padding.left, padding.top + chartHeight);
        ctx.lineTo(width - padding.right, padding.top + chartHeight);
        ctx.stroke();

        ctx.fillStyle = '#00d4ff';
        ctx.font = '12px Arial';
        ctx.textAlign = 'left';
        ctx.fillText('时间轴 (秒)', width / 2 - 25, height - 10);
    }
}
