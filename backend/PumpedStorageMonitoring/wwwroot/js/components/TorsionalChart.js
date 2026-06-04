export class TorsionalChart {
    constructor(containerId, options = {}) {
        this.container = document.getElementById(containerId);
        this.options = {
            width: options.width || 700,
            height: options.height || 400,
            showWaveform: options.showWaveform !== false,
            showSpectrum: options.showSpectrum !== false,
            onOscillationChange: options.onOscillationChange || null
        };
        this.data = null;
        this.init();
    }

    init() {
        if (!this.container) return;

        this.container.innerHTML = `
            <div class="torsional-chart-container">
                <div class="torsional-header">
                    <h3>轴系扭振监测</h3>
                    <span class="oscillation-source-badge" id="oscillation-source-badge">--</span>
                </div>
                <div class="torsional-charts">
                    <div class="chart-section">
                        <h4>扭矩波形</h4>
                        <canvas id="torsion-waveform-canvas"></canvas>
                    </div>
                    <div class="chart-section">
                        <h4>频谱分析</h4>
                        <canvas id="torsion-spectrum-canvas"></canvas>
                    </div>
                </div>
                <div class="torsional-info">
                    <div class="info-grid">
                        <div class="info-card">
                            <div class="info-label">扭振幅值</div>
                            <div class="info-value" id="torsion-amp">--</div>
                            <div class="info-unit">N·m</div>
                        </div>
                        <div class="info-card">
                            <div class="info-label">振荡频率</div>
                            <div class="info-value" id="torsion-freq">--</div>
                            <div class="info-unit">Hz</div>
                        </div>
                        <div class="info-card">
                            <div class="info-label">寿命损耗</div>
                            <div class="info-value" id="life-consumption">--</div>
                            <div class="info-unit">%</div>
                        </div>
                        <div class="info-card">
                            <div class="info-label">剩余寿命</div>
                            <div class="info-value" id="remaining-life">--</div>
                            <div class="info-unit">小时</div>
                        </div>
                    </div>
                    <div class="electrical-info">
                        <h4>电气-机械分离分析</h4>
                        <div class="electrical-grid">
                            <div class="electrical-item">
                                <span class="electrical-label">相干性:</span>
                                <span id="electrical-coherence">--</span>
                            </div>
                            <div class="electrical-item">
                                <span class="electrical-label">相位差:</span>
                                <span id="phase-diff">--</span>
                            </div>
                            <div class="electrical-item">
                                <span class="electrical-label">功率因数变化:</span>
                                <span id="pf-variation">--</span>
                            </div>
                            <div class="electrical-item">
                                <span class="electrical-label">机械分量:</span>
                                <span id="mechanical-ratio">--</span>
                            </div>
                        </div>
                        <div class="amplitude-compare">
                            <div class="compare-item">
                                <span>原始幅值:</span>
                                <span id="original-amp">-- N·m</span>
                            </div>
                            <div class="compare-item">
                                <span>修正后:</span>
                                <span id="corrected-amp">-- N·m</span>
                            </div>
                        </div>
                    </div>
                    <div class="torsional-recommendation" id="torsional-recommendation">
                        等待数据...
                    </div>
                </div>
            </div>
        `;

        this.waveformCanvas = document.getElementById('torsion-waveform-canvas');
        this.spectrumCanvas = document.getElementById('torsion-spectrum-canvas');
        this.waveformCtx = this.waveformCanvas?.getContext('2d');
        this.spectrumCtx = this.spectrumCanvas?.getContext('2d');
        this.resizeCanvases();
        window.addEventListener('resize', () => this.resizeCanvases());
    }

    resizeCanvases() {
        if (this.waveformCanvas) {
            const parent = this.waveformCanvas.parentElement;
            this.waveformCanvas.width = parent.clientWidth - 20;
            this.waveformCanvas.height = 150;
        }
        if (this.spectrumCanvas) {
            const parent = this.spectrumCanvas.parentElement;
            this.spectrumCanvas.width = parent.clientWidth - 20;
            this.spectrumCanvas.height = 150;
        }
    }

    update(data) {
        this.data = data;
        this.renderWaveform();
        this.renderSpectrum();
        this.updateInfo();
    }

    renderWaveform() {
        if (!this.waveformCtx || !this.data) return;

        const ctx = this.waveformCtx;
        const width = this.waveformCanvas.width;
        const height = this.waveformCanvas.height;

        ctx.clearRect(0, 0, width, height);
        ctx.fillStyle = '#1a1a2e';
        ctx.fillRect(0, 0, width, height);

        ctx.strokeStyle = '#444';
        ctx.lineWidth = 1;
        ctx.beginPath();
        ctx.moveTo(0, height / 2);
        ctx.lineTo(width, height / 2);
        ctx.stroke();

        const waveform = this.data.torqueWaveform || [];
        if (waveform.length === 0) return;

        const maxVal = Math.max(...waveform.map(Math.abs), 1);
        const yScale = (height / 2 - 10) / maxVal;

        ctx.beginPath();
        ctx.strokeStyle = '#ff6b6b';
        ctx.lineWidth = 2;

        for (let i = 0; i < waveform.length; i++) {
            const x = (i / (waveform.length - 1)) * width;
            const y = height / 2 - waveform[i] * yScale;
            if (i === 0) ctx.moveTo(x, y);
            else ctx.lineTo(x, y);
        }
        ctx.stroke();
    }

    renderSpectrum() {
        if (!this.spectrumCtx || !this.data) return;

        const ctx = this.spectrumCtx;
        const width = this.spectrumCanvas.width;
        const height = this.spectrumCanvas.height;

        ctx.clearRect(0, 0, width, height);
        ctx.fillStyle = '#1a1a2e';
        ctx.fillRect(0, 0, width, height);

        const freqs = this.data.spectrumFreqs || [];
        const amps = this.data.spectrumAmps || [];
        if (freqs.length === 0) return;

        const maxAmp = Math.max(...amps, 1);
        const maxFreq = Math.min(Math.max(...freqs, 1), 100);

        ctx.beginPath();
        ctx.strokeStyle = '#4ecdc4';
        ctx.lineWidth = 2;

        for (let i = 0; i < freqs.length; i++) {
            if (freqs[i] > maxFreq) break;
            const x = (freqs[i] / maxFreq) * width;
            const y = height - (amps[i] / maxAmp) * height * 0.9;
            if (i === 0) ctx.moveTo(x, y);
            else ctx.lineTo(x, y);
        }
        ctx.stroke();
    }

    updateInfo() {
        if (!this.data) return;

        const sourceBadge = document.getElementById('oscillation-source-badge');
        const ampEl = document.getElementById('torsion-amp');
        const freqEl = document.getElementById('torsion-freq');
        const lifeEl = document.getElementById('life-consumption');
        const remainingEl = document.getElementById('remaining-life');
        const coherenceEl = document.getElementById('electrical-coherence');
        const phaseEl = document.getElementById('phase-diff');
        const pfEl = document.getElementById('pf-variation');
        const ratioEl = document.getElementById('mechanical-ratio');
        const originalAmpEl = document.getElementById('original-amp');
        const correctedAmpEl = document.getElementById('corrected-amp');
        const recommendationEl = document.getElementById('torsional-recommendation');

        const sourceNames = {
            0: '未知',
            1: '纯电气',
            2: '纯机械',
            3: '混合'
        };

        const sourceColors = {
            0: '#888',
            1: '#f0ad4e',
            2: '#5cb85c',
            3: '#4a90d9'
        };

        const source = this.data.oscillationSource || 0;

        if (sourceBadge) {
            sourceBadge.textContent = sourceNames[source] || '未知';
            sourceBadge.style.backgroundColor = sourceColors[source] || '#888';
        }

        if (ampEl) {
            ampEl.textContent = (this.data.oscillationAmplitudeNm || 0).toFixed(0);
        }
        if (freqEl) {
            freqEl.textContent = (this.data.oscillationFrequencyHz || 0).toFixed(2);
        }
        if (lifeEl) {
            lifeEl.textContent = (this.data.lifeConsumptionPercentage || 0).toFixed(2);
        }
        if (remainingEl) {
            remainingEl.textContent = (this.data.remainingUsefulLifeHours || 0).toFixed(0);
        }

        if (coherenceEl) {
            coherenceEl.textContent = (this.data.electricalCoherence || 0).toFixed(3);
        }
        if (phaseEl) {
            phaseEl.textContent = `${(this.data.speedPowerPhaseDiff || 0).toFixed(1)}°`;
        }
        if (pfEl) {
            pfEl.textContent = (this.data.powerFactorVariation || 0).toFixed(4);
        }
        if (ratioEl) {
            ratioEl.textContent = `${((this.data.mechanicalComponentRatio || 0) * 100).toFixed(0)}%`;
        }

        if (originalAmpEl) {
            originalAmpEl.textContent = `${(this.data.originalOscillationAmp || 0).toFixed(0)} N·m`;
        }
        if (correctedAmpEl) {
            correctedAmpEl.textContent = `${(this.data.correctedOscillationAmp || 0).toFixed(0)} N·m`;
        }

        if (recommendationEl) {
            recommendationEl.textContent = this.data.recommendedAction || '数据不足';
        }

        if (this.options.onOscillationChange) {
            this.options.onOscillationChange(this.data);
        }
    }

    destroy() {
        if (this.container) {
            this.container.innerHTML = '';
        }
    }
}
