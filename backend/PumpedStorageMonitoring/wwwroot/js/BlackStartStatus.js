class BlackStartStatus {
    constructor() {
        this.statuses = [];
    }

    renderSidebar(containerId) {
        const container = document.getElementById(containerId);
        if (!container) return;

        container.innerHTML = '';

        this.statuses.forEach(status => {
            const item = document.createElement('div');
            item.className = 'blackstart-unit-item';

            const lightColor = this.getLightColor(status.readiness);

            item.innerHTML = `
                <div class="unit-label">${status.unitName}</div>
                <div class="traffic-light ${status.readiness === 2 ? 'ready' : status.readiness === 1 ? 'partial' : 'not-ready'}">
                    <div class="light" style="background-color: ${lightColor}; box-shadow: 0 0 15px ${lightColor};"></div>
                </div>
                <div class="unit-readiness">${this.getReadinessName(status.readiness)}</div>
            `;

            item.style.cursor = 'pointer';
            item.addEventListener('click', () => {
                if (window.App && window.App.selectUnit) {
                    window.App.selectUnit(status.unitId);
                }
            });

            container.appendChild(item);
        });
    }

    renderOverview(containerId, assessment) {
        const container = document.getElementById(containerId);
        if (!container) return;

        const lightColor = this.getLightColor(assessment.overallReadiness);
        const readinessName = this.getReadinessName(assessment.overallReadiness);

        container.innerHTML = `
            <div class="blackstart-overview-card">
                <div class="large-traffic-light">
                    <div class="large-light" style="background-color: ${lightColor}; box-shadow: 0 0 30px ${lightColor};"></div>
                </div>
                <div class="overview-info">
                    <h4>黑启动就绪状态</h4>
                    <div class="readiness-label ${assessment.overallReadiness === 2 ? 'ready' : assessment.overallReadiness === 1 ? 'partial' : 'not-ready'}">
                        ${readinessName}
                    </div>
                    <div class="readiness-score">
                        综合评分: <strong>${(assessment.readinessScore * 100).toFixed(1)}%</strong>
                    </div>
                    ${assessment.assessmentNotes ? `<div class="notes">${assessment.assessmentNotes}</div>` : ''}
                </div>
            </div>
        `;
    }

    renderSubsystems(containerId, assessment) {
        const container = document.getElementById(containerId);
        if (!container) return;

        const subsystems = [
            { name: '直流系统', ok: assessment.dcSystemOk, value: `${assessment.dcSystemVoltage.toFixed(1)}V / ${assessment.dcSystemCapacity.toFixed(0)}Ah` },
            { name: '调速器油压', ok: assessment.governorOk, value: `${assessment.governorOilPressure.toFixed(1)}MPa` },
            { name: '球阀操作电源', ok: assessment.ballValvePowerOk, value: `${assessment.ballValvePowerVoltage.toFixed(1)}V` },
            { name: '润滑油压力', ok: assessment.lubricationOk, value: `${assessment.lubricationPressure.toFixed(2)}MPa` },
            { name: '冷却水压力', ok: assessment.coolingOk, value: `${assessment.coolingWaterPressure.toFixed(2)}MPa` },
            { name: '制动系统压力', ok: assessment.brakeOk, value: `${assessment.brakePressure.toFixed(2)}MPa` },
            { name: '辅助系统', ok: assessment.auxiliarySystemsOk, value: assessment.auxiliarySystemsOk ? '正常' : '异常' }
        ];

        container.innerHTML = '';

        subsystems.forEach(sub => {
            const card = document.createElement('div');
            card.className = `subsystem-card ${sub.ok ? 'ok' : 'fault'}`;
            card.innerHTML = `
                <div class="subsystem-indicator">
                    <div class="indicator-light" style="background-color: ${sub.ok ? '#00ff00' : '#ff0000'}; box-shadow: 0 0 10px ${sub.ok ? '#00ff00' : '#ff0000'};"></div>
                </div>
                <div class="subsystem-info">
                    <div class="subsystem-name">${sub.name}</div>
                    <div class="subsystem-value">${sub.value}</div>
                    <div class="subsystem-status">${sub.ok ? '正常' : '异常'}</div>
                </div>
            `;
            container.appendChild(card);
        });
    }

    getLightColor(readiness) {
        switch (readiness) {
            case 2: return '#00ff00';
            case 1: return '#ffff00';
            case 0:
            default: return '#ff0000';
        }
    }

    getReadinessName(readiness) {
        switch (readiness) {
            case 2: return '具备';
            case 1: return '部分具备';
            case 0:
            default: return '不具备';
        }
    }
}
