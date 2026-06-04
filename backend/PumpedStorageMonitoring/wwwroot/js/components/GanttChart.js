export class GanttChart {
    constructor(containerId, options = {}) {
        this.container = document.getElementById(containerId);
        this.options = {
            width: options.width || 700,
            height: options.height || 300,
            showAdjusted: options.showAdjusted !== false,
            onSequenceChange: options.onSequenceChange || null
        };
        this.data = null;
        this.init();
    }

    init() {
        if (!this.container) return;

        this.container.innerHTML = `
            <div class="gantt-chart-container">
                <div class="gantt-header">
                    <h3>球阀-导叶协同控制时序</h3>
                    <div class="gantt-status">
                        <span id="gantt-feasibility">--</span>
                        <span id="gantt-adjusted-badge" class="hidden">已调整</span>
                    </div>
                </div>
                <div class="gantt-chart-area">
                    <canvas id="gantt-canvas"></canvas>
                </div>
                <div class="gantt-legend">
                    <div class="legend-item">
                        <span class="legend-color optimal"></span>
                        <span>最优时序</span>
                    </div>
                    <div class="legend-item">
                        <span class="legend-color adjusted"></span>
                        <span>调整后时序</span>
                    </div>
                    <div class="legend-item">
                        <span class="legend-color ball-valve"></span>
                        <span>球阀</span>
                    </div>
                    <div class="legend-item">
                        <span class="legend-color guide-vane"></span>
                        <span>导叶</span>
                    </div>
                </div>
                <div class="gantt-details">
                    <div class="detail-grid">
                        <div class="detail-item">
                            <span class="detail-label">水头</span>
                            <span id="gantt-head">-- m</span>
                        </div>
                        <div class="detail-item">
                            <span class="detail-label">压力上升</span>
                            <span id="gantt-pressure">-- %</span>
                        </div>
                        <div class="detail-item">
                            <span class="detail-label">转速上升</span>
                            <span id="gantt-speed">-- %</span>
                        </div>
                        <div class="detail-item">
                            <span class="detail-label">总时间</span>
                            <span id="gantt-total">-- s</span>
                        </div>
                    </div>
                    <div class="equipment-health">
                        <div class="health-item">
                            <span class="health-label">球阀状态:</span>
                            <span id="ball-valve-health">--</span>
                        </div>
                        <div class="health-item">
                            <span class="health-label">导叶状态:</span>
                            <span id="guide-vane-health">--</span>
                        </div>
                    </div>
                    <div class="adjustment-reason" id="adjustment-reason"></div>
                </div>
            </div>
        `;

        this.canvas = document.getElementById('gantt-canvas');
        this.ctx = this.canvas?.getContext('2d');
        this.resizeCanvas();
        window.addEventListener('resize', () => this.resizeCanvas());
    }

    resizeCanvas() {
        if (!this.canvas) return;
        const parent = this.canvas.parentElement;
        this.canvas.width = parent.clientWidth;
        this.canvas.height = 200;
    }

    update(data) {
        this.data = data;
        this.render();
        this.updateDetails();
    }

    render() {
        if (!this.ctx || !this.data) return;

        const ctx = this.ctx;
        const width = this.canvas.width;
        const height = this.canvas.height;

        ctx.clearRect(0, 0, width, height);
        ctx.fillStyle = '#f5f5f5';
        ctx.fillRect(0, 0, width, height);

        const optimal = this.data.optimalSequence;
        const adjusted = this.data.adjustedSequence;
        const hasAdjusted = adjusted && this.data.wasAdjusted;

        const maxTime = Math.max(
            (optimal?.ballValveDuration || 0) + (optimal?.ballValveStartDelay || 0),
            (optimal?.guideVaneDuration || 0) + (optimal?.guideVaneStartDelay || 0),
            hasAdjusted ? (adjusted?.ballValveDuration || 0) + (adjusted?.ballValveStartDelay || 0) : 0,
            hasAdjusted ? (adjusted?.guideVaneDuration || 0) + (adjusted?.guideVaneStartDelay || 0) : 0,
            30
        );

        const rowHeight = 50;
        const rowY = [60, 130];
        const padding = 80;
        const chartWidth = width - padding - 20;

        ctx.strokeStyle = '#ddd';
        ctx.lineWidth = 1;
        for (let i = 0; i <= 5; i++) {
            const x = padding + (chartWidth / 5) * i;
            ctx.beginPath();
            ctx.moveTo(x, 30);
            ctx.lineTo(x, height - 10);
            ctx.stroke();

            ctx.fillStyle = '#666';
            ctx.font = '10px Arial';
            ctx.fillText(`${(maxTime / 5 * i).toFixed(0)}s`, x - 15, 25);
        }

        this.drawRow(ctx, '球阀', rowY[0], padding, chartWidth,
            optimal?.ballValveStartDelay || 0, optimal?.ballValveDuration || 0,
            hasAdjusted ? adjusted?.ballValveStartDelay : null,
            hasAdjusted ? adjusted?.ballValveDuration : null,
            maxTime, '#4a90d9', '#2e5a8a');

        this.drawRow(ctx, '导叶', rowY[1], padding, chartWidth,
            optimal?.guideVaneStartDelay || 0, optimal?.guideVaneDuration || 0,
            hasAdjusted ? adjusted?.guideVaneStartDelay : null,
            hasAdjusted ? adjusted?.guideVaneDuration : null,
            maxTime, '#5cb85c', '#3d8b3d');

        ctx.fillStyle = '#333';
        ctx.font = 'bold 12px Arial';
        ctx.fillText('最优时序', padding, 20);
    }

    drawRow(ctx, label, y, padding, chartWidth,
        optStart, optDuration, adjStart, adjDuration, maxTime, colorOpt, colorAdj) {
        const barHeight = 25;

        ctx.fillStyle = '#333';
        ctx.font = '12px Arial';
        ctx.fillText(label, 10, y + barHeight / 2 + 4);

        if (adjStart !== null && adjDuration !== null) {
            const adjX = padding + (adjStart / maxTime) * chartWidth;
            const adjW = (adjDuration / maxTime) * chartWidth;
            ctx.fillStyle = colorAdj;
            ctx.globalAlpha = 0.4;
            ctx.fillRect(adjX, y, adjW, barHeight);
            ctx.globalAlpha = 1;
            ctx.strokeStyle = colorAdj;
            ctx.lineWidth = 2;
            ctx.setLineDash([5, 5]);
            ctx.strokeRect(adjX, y, adjW, barHeight);
            ctx.setLineDash([]);
        }

        const optX = padding + (optStart / maxTime) * chartWidth;
        const optW = (optDuration / maxTime) * chartWidth;
        ctx.fillStyle = colorOpt;
        ctx.fillRect(optX, y + 2, optW, barHeight - 4);

        ctx.fillStyle = '#fff';
        ctx.font = '10px Arial';
        ctx.fillText(`${optDuration.toFixed(1)}s`, optX + optW / 2 - 15, y + barHeight / 2 + 3);
    }

    updateDetails() {
        if (!this.data) return;

        const feasibilityEl = document.getElementById('gantt-feasibility');
        const adjustedBadge = document.getElementById('gantt-adjusted-badge');
        const headEl = document.getElementById('gantt-head');
        const pressureEl = document.getElementById('gantt-pressure');
        const speedEl = document.getElementById('gantt-speed');
        const totalEl = document.getElementById('gantt-total');
        const ballValveHealth = document.getElementById('ball-valve-health');
        const guideVaneHealth = document.getElementById('guide-vane-health');
        const reasonEl = document.getElementById('adjustment-reason');

        const feasibilityNames = {
            0: '完全可执行',
            1: '需调整',
            2: '有条件可执行',
            3: '不可执行'
        };

        const healthNames = {
            0: '正常',
            1: '轻度退化',
            2: '响应迟缓',
            3: '卡涩',
            4: '故障'
        };

        const healthColors = {
            0: '#5cb85c',
            1: '#f0ad4e',
            2: '#f0ad4e',
            3: '#d9534f',
            4: '#d9534f'
        };

        if (feasibilityEl) {
            feasibilityEl.textContent = feasibilityNames[this.data.feasibility] || '未知';
            feasibilityEl.className = `feasibility-${this.data.feasibility}`;
        }

        if (adjustedBadge) {
            adjustedBadge.classList.toggle('hidden', !this.data.wasAdjusted);
        }

        if (headEl) headEl.textContent = `${this.data.head?.toFixed(0) || '--'} m`;
        if (pressureEl) pressureEl.textContent = `${(this.data.dynamicPressureRise || 0).toFixed(1)} %`;
        if (speedEl) speedEl.textContent = `${(this.data.dynamicSpeedRise || 0).toFixed(1)} %`;
        if (totalEl) totalEl.textContent = `${(this.data.dynamicTotalTime || 0).toFixed(1)} s`;

        if (ballValveHealth && this.data.ballValveHealth) {
            const status = this.data.ballValveHealth.status;
            ballValveHealth.textContent = healthNames[status] || '未知';
            ballValveHealth.style.color = healthColors[status] || '#666';
        }
        if (guideVaneHealth && this.data.guideVaneHealth) {
            const status = this.data.guideVaneHealth.status;
            guideVaneHealth.textContent = healthNames[status] || '未知';
            guideVaneHealth.style.color = healthColors[status] || '#666';
        }

        if (reasonEl) {
            reasonEl.textContent = this.data.adjustmentReason || '';
            reasonEl.style.display = this.data.adjustmentReason ? 'block' : 'none';
        }

        if (this.options.onSequenceChange) {
            this.options.onSequenceChange(this.data);
        }
    }

    destroy() {
        if (this.container) {
            this.container.innerHTML = '';
        }
    }
}
