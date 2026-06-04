export class BlackStartStatus {
    constructor(containerId, options = {}) {
        this.container = document.getElementById(containerId);
        this.options = {
            width: options.width || 400,
            showDetails: options.showDetails !== false,
            onStatusChange: options.onStatusChange || null
        };
        this.data = null;
        this.init();
    }

    init() {
        if (!this.container) return;

        this.container.innerHTML = `
            <div class="blackstart-container">
                <div class="blackstart-header">
                    <h3>黑启动能力评估</h3>
                    <div class="overall-status" id="blackstart-overall-status">
                        <div class="status-light" id="overall-status-light"></div>
                        <span id="overall-status-text">--</span>
                    </div>
                </div>
                <div class="blackstart-score">
                    <div class="score-circle">
                        <svg viewBox="0 0 100 100">
                            <circle cx="50" cy="50" r="40" class="score-bg" />
                            <circle cx="50" cy="50" r="40" class="score-fill" id="score-fill" />
                        </svg>
                        <div class="score-value" id="score-value">--</div>
                    </div>
                </div>
                <div class="component-statuses" id="component-statuses">
                </div>
                <div class="battery-health" id="battery-health-section">
                    <h4>蓄电池健康状态</h4>
                    <div class="battery-info">
                        <div class="battery-item">
                            <span class="battery-label">内阻:</span>
                            <span id="battery-resistance">--</span>
                        </div>
                        <div class="battery-item">
                            <span class="battery-label">健康等级:</span>
                            <span id="battery-health-level">--</span>
                        </div>
                        <div class="battery-item">
                            <span class="battery-label">原始容量:</span>
                            <span id="original-capacity">--</span>
                        </div>
                        <div class="battery-item">
                            <span class="battery-label">修正后容量:</span>
                            <span id="corrected-capacity">--</span>
                        </div>
                        <div class="battery-item">
                            <span class="battery-label">老化系数:</span>
                            <span id="aging-factor">--</span>
                        </div>
                    </div>
                    <div class="battery-diagnosis" id="battery-diagnosis"></div>
                </div>
                <div class="blackstart-notes" id="blackstart-notes"></div>
                <div class="blackstart-actions" id="blackstart-actions"></div>
            </div>
        `;
    }

    update(data) {
        this.data = data;
        this.updateOverallStatus();
        this.updateScore();
        this.updateComponents();
        this.updateBatteryHealth();
        this.updateNotes();

        if (this.options.onStatusChange) {
            this.options.onStatusChange(data);
        }
    }

    updateOverallStatus() {
        const statusLight = document.getElementById('overall-status-light');
        const statusText = document.getElementById('overall-status-text');

        if (!statusLight || !statusText || !this.data) return;

        const readiness = this.data.overallReadiness;
        const statusNames = {
            0: '未就绪',
            1: '部分就绪',
            2: '就绪'
        };

        const statusColors = {
            0: '#ff4444',
            1: '#ffaa00',
            2: '#00ff00'
        };

        statusText.textContent = statusNames[readiness] || '未知';
        statusLight.style.backgroundColor = statusColors[readiness] || '#888';
        statusLight.classList.remove('ready', 'partial', 'not-ready');
        statusLight.classList.add(
            readiness === 2 ? 'ready' : readiness === 1 ? 'partial' : 'not-ready'
        );
    }

    updateScore() {
        const scoreFill = document.getElementById('score-fill');
        const scoreValue = document.getElementById('score-value');

        if (!scoreFill || !scoreValue || !this.data) return;

        const score = this.data.readinessScore || 0;
        scoreValue.textContent = `${score.toFixed(0)}%`;

        const circumference = 2 * Math.PI * 40;
        const offset = circumference - (score / 100) * circumference;
        scoreFill.style.strokeDasharray = `${circumference} ${circumference}`;
        scoreFill.style.strokeDashoffset = offset;

        scoreFill.style.stroke = score >= 80 ? '#00ff00' : score >= 50 ? '#ffaa00' : '#ff4444';
    }

    updateComponents() {
        const container = document.getElementById('component-statuses');
        if (!container || !this.data?.components) return;

        container.innerHTML = '';

        this.data.components.forEach(comp => {
            const statusColors = {
                0: '#5cb85c',
                1: '#f0ad4e',
                2: '#d9534f'
            };

            const statusIcons = {
                0: '✓',
                1: '!',
                2: '✗'
            };

            const compEl = document.createElement('div');
            compEl.className = 'component-item';
            compEl.innerHTML = `
                <div class="component-indicator" style="background-color: ${statusColors[comp.status]}">
                    ${statusIcons[comp.status]}
                </div>
                <div class="component-info">
                    <div class="component-name">${comp.componentName}</div>
                    <div class="component-value">
                        ${comp.currentValue?.toFixed(2)} ${comp.unit} / ${comp.threshold} ${comp.unit}
                    </div>
                </div>
            `;
            container.appendChild(compEl);
        });
    }

    updateBatteryHealth() {
        const resistanceEl = document.getElementById('battery-resistance');
        const healthLevelEl = document.getElementById('battery-health-level');
        const originalCapEl = document.getElementById('original-capacity');
        const correctedCapEl = document.getElementById('corrected-capacity');
        const agingFactorEl = document.getElementById('aging-factor');
        const diagnosisEl = document.getElementById('battery-diagnosis');

        const battery = this.data?.batteryHealth;
        if (!battery) return;

        const healthNames = {
            0: '全新',
            1: '良好',
            2: '轻度老化',
            3: '严重老化',
            4: '寿命末期'
        };

        if (resistanceEl) {
            resistanceEl.textContent = `${battery.internalResistance?.toFixed(1)} mΩ`;
        }
        if (healthLevelEl) {
            healthLevelEl.textContent = healthNames[battery.healthLevel] || '未知';
        }
        if (originalCapEl) {
            originalCapEl.textContent = `${(this.data.originalCapacityEstimate || 0).toFixed(0)} Ah`;
        }
        if (correctedCapEl) {
            correctedCapEl.textContent = `${(this.data.resistanceCorrectedCapacity || 0).toFixed(0)} Ah`;
        }
        if (agingFactorEl) {
            agingFactorEl.textContent = (battery.agingFactor || 1).toFixed(2);
        }
        if (diagnosisEl) {
            diagnosisEl.textContent = battery.diagnosis || '';
        }
    }

    updateNotes() {
        const notesEl = document.getElementById('blackstart-notes');
        const actionsEl = document.getElementById('blackstart-actions');

        if (notesEl) {
            notesEl.textContent = this.data?.assessmentNotes || '';
        }
        if (actionsEl) {
            actionsEl.textContent = this.data?.recommendedActions || '';
        }
    }

    destroy() {
        if (this.container) {
            this.container.innerHTML = '';
        }
    }
}
