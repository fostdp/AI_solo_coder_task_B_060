export class CavitationChart {
    constructor(containerId, options = {}) {
        this.container = document.getElementById(containerId);
        this.options = {
            width: options.width || 600,
            height: options.height || 400,
            showSpectrum: options.showSpectrum !== false,
            showIntensityGauge: options.showIntensityGauge !== false,
            onIntensityChange: options.onIntensityChange || null
        };
        this.data = null;
        this.animationId = null;
        this.init();
    }

    init() {
        if (!this.container) return;

        this.container.innerHTML = `
            <div class="cavitation-chart-container">
                <div class="cavitation-header">
                    <h3>空化监测</h3>
                    <span class="intensity-badge" id="cavitation-intensity-badge">--</span>
                </div>
                <div class="cavitation-content">
                    <div class="cavitation-spectrum">
                        <canvas id="cavitation-spectrum-canvas"></canvas>
                    </div>
                    <div class="cavitation-gauge">
                        <div class="gauge-container">
                            <div class="gauge-title">空化强度</div>
                            <div class="gauge-bar">
                                <div class="gauge-fill" id="cavitation-gauge-fill"></div>
                            </div>
                            <div class="gauge-labels">
                                <span>正常</span>
                                <span>轻度</span>
                                <span>中度</span>
                                <span>严重</span>
                                <span>危急</span>
                            </div>
                        </div>
                        <div class="cavitation-info">
                            <div class="info-row">
                                <span class="info-label">特征频率:</span>
                                <span id="cavitation-freq">-- Hz</span>
                            </div>
                            <div class="info-row">
                                <span class="info-label">工况区域:</span>
                                <span id="cavitation-zone">--</span>
                            </div>
                            <div class="info-row">
                                <span class="info-label">检测模式:</span>
                                <span id="cavitation-pattern">--</span>
                            </div>
                            <div class="info-row">
                                <span class="info-label">涡带频率:</span>
                                <span id="vortex-freq">-- Hz</span>
                            </div>
                        </div>
                    </div>
                </div>
                <div class="cavitation-recommendation" id="cavitation-recommendation">
                    等待数据...
                </div>
            </div>
        `;

        this.canvas = document.getElementById('cavitation-spectrum-canvas');
        this.ctx = this.canvas?.getContext('2d');
        this.resizeCanvas();
        window.addEventListener('resize', () => this.resizeCanvas());
    }

    resizeCanvas() {
        if (!this.canvas) return;
        const parent = this.canvas.parentElement;
        this.canvas.width = parent.clientWidth;
        this.canvas.height = 250;
    }

    update(data) {
        this.data = data;
        this.render();
        this.updateInfo();
    }

    render() {
        if (!this.ctx || !this.data) return;

        const ctx = this.ctx;
        const width = this.canvas.width;
        const height = this.canvas.height;

        ctx.clearRect(0, 0, width, height);
        ctx.fillStyle = '#1a1a2e';
        ctx.fillRect(0, 0, width, height);

        ctx.strokeStyle = '#333';
        ctx.lineWidth = 1;
        for (let i = 0; i <= 5; i++) {
            const y = (height / 5) * i;
            ctx.beginPath();
            ctx.moveTo(0, y);
            ctx.lineTo(width, y);
            ctx.stroke();
        }

        const freqs = this.data.demodulatedSpectrumFreqs || [];
        const amps = this.data.demodulatedSpectrumAmps || [];

        if (freqs.length === 0) return;

        const maxAmp = Math.max(...amps, 1);
        const maxFreq = Math.max(...freqs, 100);

        ctx.beginPath();
        ctx.strokeStyle = '#00ff88';
        ctx.lineWidth = 2;

        for (let i = 0; i < freqs.length; i++) {
            const x = (freqs[i] / maxFreq) * width;
            const y = height - (amps[i] / maxAmp) * height * 0.9;
            if (i === 0) ctx.moveTo(x, y);
            else ctx.lineTo(x, y);
        }
        ctx.stroke();

        ctx.fillStyle = '#888';
        ctx.font = '12px Arial';
        ctx.fillText('0 Hz', 5, height - 5);
        ctx.fillText(`${maxFreq.toFixed(0)} Hz`, width - 50, height - 5);
    }

    updateInfo() {
        if (!this.data) return;

        const intensityBadge = document.getElementById('cavitation-intensity-badge');
        const gaugeFill = document.getElementById('cavitation-gauge-fill');
        const freqEl = document.getElementById('cavitation-freq');
        const zoneEl = document.getElementById('cavitation-zone');
        const patternEl = document.getElementById('cavitation-pattern');
        const vortexFreqEl = document.getElementById('vortex-freq');
        const recommendationEl = document.getElementById('cavitation-recommendation');

        const levelColors = {
            0: '#00ff00',
            1: '#ffff00',
            2: '#ffaa00',
            3: '#ff4444',
            4: '#ff0000'
        };

        const levelNames = {
            0: '正常',
            1: '轻度',
            2: '中度',
            3: '严重',
            4: '危急'
        };

        const zoneNames = {
            0: '停机',
            1: '低负荷',
            2: '中负荷',
            3: '高负荷',
            4: '抽水'
        };

        const patternNames = {
            0: '无',
            1: '涡带',
            2: '空化气泡',
            3: '混合'
        };

        const level = this.data.intensityLevel || 0;
        const intensity = this.data.cavitationIntensity || 0;

        if (intensityBadge) {
            intensityBadge.textContent = levelNames[level] || '未知';
            intensityBadge.style.backgroundColor = levelColors[level] || '#888';
            intensityBadge.style.color = level > 1 ? '#fff' : '#000';
        }

        if (gaugeFill) {
            const percent = Math.min(intensity * 100, 100);
            gaugeFill.style.width = `${percent}%`;
            gaugeFill.style.backgroundColor = levelColors[level] || '#888';
        }

        if (freqEl) {
            freqEl.textContent = `${(this.data.cavitationCharacteristicFreq || 0).toFixed(1)} Hz`;
        }
        if (zoneEl) {
            zoneEl.textContent = zoneNames[this.data.operatingZone] || '未知';
        }
        if (patternEl) {
            patternEl.textContent = patternNames[this.data.detectedPattern] || '未知';
        }
        if (vortexFreqEl) {
            vortexFreqEl.textContent = this.data.vortexRopeFreq > 0
                ? `${this.data.vortexRopeFreq.toFixed(2)} Hz`
                : '未检测';
        }
        if (recommendationEl) {
            recommendationEl.textContent = this.data.recommendedAction || '数据不足';
            recommendationEl.className = `cavitation-recommendation level-${level}`;
        }

        if (this.options.onIntensityChange) {
            this.options.onIntensityChange(this.data);
        }
    }

    destroy() {
        if (this.animationId) {
            cancelAnimationFrame(this.animationId);
        }
        if (this.container) {
            this.container.innerHTML = '';
        }
    }
}
