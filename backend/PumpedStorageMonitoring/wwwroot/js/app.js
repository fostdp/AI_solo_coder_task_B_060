const AppState = {
    selectedUnitId: 1,
    units: [],
    currentValues: [],
    selectedPoint: null,
    alarms: [],
    currentTab: 'monitoring',
    cavitationData: {},
    torsionalData: {},
    blackstartStatuses: []
};

let profileCanvas = null;
let thumbnailGrid = null;
let waveformChart = null;
let spectrumChart = null;
let cavitationSpectrumChart = null;
let ganttChart = null;
let torqueWaveformChart = null;
let blackStartStatus = null;

async function initApp() {
    profileCanvas = new ProfileCanvas('unit-diagram');
    profileCanvas.onPointClick = handlePointClick;
    profileCanvas.startAnimation();

    thumbnailGrid = new ThumbnailGrid('units-grid');
    thumbnailGrid.onUnitSelect = handleUnitSelect;

    document.getElementById('close-panel').addEventListener('click', closeDetailPanel);

    blackStartStatus = new BlackStartStatus();

    setupTabNavigation();
    setupSynergisticControls();

    await loadUnits();
    await selectUnit(1);

    setInterval(updateTime, 1000);
    setInterval(updateUnitData, 2000);
    setInterval(updateAlarms, 5000);
    setInterval(updateCavitationData, 3000);
    setInterval(updateTorsionalData, 2000);
    setInterval(updateBlackStartStatus, 5000);
    setInterval(updateBubbleCloud, 3000);
}

function setupTabNavigation() {
    const tabButtons = document.querySelectorAll('.tab-btn');
    tabButtons.forEach(btn => {
        btn.addEventListener('click', () => {
            const tabId = btn.dataset.tab;
            switchTab(tabId);
        });
    });
}

function switchTab(tabId) {
    AppState.currentTab = tabId;

    document.querySelectorAll('.tab-btn').forEach(btn => {
        btn.classList.toggle('active', btn.dataset.tab === tabId);
    });

    document.querySelectorAll('.tab-content').forEach(content => {
        content.classList.toggle('active', content.id === `tab-${tabId}`);
    });

    if (tabId === 'cavitation') {
        renderCavitationData(AppState.cavitationData[AppState.selectedUnitId]);
    } else if (tabId === 'torsional') {
        renderTorsionalData(AppState.torsionalData[AppState.selectedUnitId]);
    } else if (tabId === 'blackstart') {
        loadBlackStartData();
    }
}

function setupSynergisticControls() {
    const optimizeBtn = document.getElementById('optimize-btn');
    if (optimizeBtn) {
        optimizeBtn.addEventListener('click', handleOptimize);
    }

    const resetDamageBtn = document.getElementById('reset-damage-btn');
    if (resetDamageBtn) {
        resetDamageBtn.addEventListener('click', handleResetDamage);
    }
}

async function handleOptimize() {
    const select = document.getElementById('transition-select');
    if (!select) return;

    const [fromCondition, toCondition] = select.value.split('_').map(Number);
    const btn = document.getElementById('optimize-btn');
    btn.disabled = true;
    btn.textContent = '计算中...';

    try {
        const result = await API.synergistic.optimize(AppState.selectedUnitId, fromCondition, toCondition);
        renderSynergisticResult(result);
    } catch (error) {
        console.error('Optimization failed:', error);
        document.getElementById('synergistic-suggestion').textContent = '计算失败，请重试';
    } finally {
        btn.disabled = false;
        btn.textContent = '计算最优时序';
    }
}

async function handleResetDamage() {
    if (confirm('确定要重置该机组的累积损伤数据吗？')) {
        try {
            await API.torsional.resetDamage(AppState.selectedUnitId);
            alert('累积损伤已重置');
            await updateTorsionalData();
        } catch (error) {
            console.error('Reset damage failed:', error);
            alert('重置失败，请重试');
        }
    }
}

function updateTime() {
    const now = new Date();
    document.getElementById('current-time').textContent = now.toLocaleString('zh-CN');
}

async function loadUnits() {
    try {
        AppState.units = await API.getUnits();
        thumbnailGrid.setUnits(AppState.units);
    } catch (error) {
        console.error('Failed to load units:', error);
    }
}

async function handleUnitSelect(unitId) {
    await selectUnit(unitId);
}

async function selectUnit(unitId) {
    AppState.selectedUnitId = unitId;
    thumbnailGrid.setSelectedUnit(unitId);
    await updateUnitData();

    const points = await API.getUnitPoints(unitId);
    profileCanvas.setPoints(points);

    if (AppState.currentTab === 'cavitation') {
        renderCavitationData(AppState.cavitationData[unitId]);
    } else if (AppState.currentTab === 'torsional') {
        renderTorsionalData(AppState.torsionalData[unitId]);
    } else if (AppState.currentTab === 'blackstart') {
        loadBlackStartData();
    }
}

async function updateCavitationData() {
    for (let unitId = 1; unitId <= 4; unitId++) {
        try {
            const data = await API.cavitation.getStatus(unitId);
            AppState.cavitationData[unitId] = data;

            if (unitId === AppState.selectedUnitId && AppState.currentTab === 'cavitation') {
                renderCavitationData(data);
            }
        } catch (error) {
            console.error(`Failed to load cavitation data for unit ${unitId}:`, error);
        }
    }
}

async function updateTorsionalData() {
    for (let unitId = 1; unitId <= 4; unitId++) {
        try {
            const data = await API.torsional.getStatus(unitId);
            AppState.torsionalData[unitId] = data;

            if (unitId === AppState.selectedUnitId && AppState.currentTab === 'torsional') {
                renderTorsionalData(data);
            }
        } catch (error) {
            console.error(`Failed to load torsional data for unit ${unitId}:`, error);
        }
    }
}

async function updateBlackStartStatus() {
    try {
        const statuses = await API.blackstart.getAllStatus();
        AppState.blackstartStatuses = statuses;
        blackStartStatus.statuses = statuses;
        blackStartStatus.renderSidebar('blackstart-status-container');
    } catch (error) {
        console.error('Failed to load black start status:', error);
    }
}

async function updateBubbleCloud() {
    const unitId = AppState.selectedUnitId;
    try {
        const data = AppState.cavitationData[unitId];
        if (data && data.exceedsThreshold) {
            const bubbleState = {
                isActive: true,
                intensity: Math.min(data.cavitationIntensity * 10, 1)
            };
            profileCanvas.setCavitationState(bubbleState);
        } else {
            profileCanvas.setCavitationState({ isActive: false, intensity: 0, bubbles: [] });
        }
    } catch (error) {
        console.error('Failed to update bubble cloud:', error);
    }
}

async function loadBlackStartData() {
    try {
        const assessment = await API.blackstart.getAssessment(AppState.selectedUnitId);
        renderBlackStartData(assessment);
    } catch (error) {
        console.error('Failed to load black start assessment:', error);
    }
}

function renderCavitationData(data) {
    if (!data) return;

    const levelNames = ['无', '轻微', '中度', '严重', '危急'];
    const levelColors = ['#00ff88', '#ffff00', '#ffaa00', '#ff4444', '#ff0000'];

    document.getElementById('cavitation-level').textContent = levelNames[Math.min(data.intensityLevel || 0, 4)];
    document.getElementById('cavitation-level').style.color = levelColors[Math.min(data.intensityLevel || 0, 4)];
    document.getElementById('modulation-index').textContent = (data.modulationIndex || 0).toFixed(3);
    document.getElementById('cavitation-freq').textContent = (data.cavitationCharacteristicFreq || 0).toFixed(1) + ' Hz';
    document.getElementById('high-freq-energy').textContent = (data.highFrequencyEnergy || 0).toFixed(4);

    if (data.recommendedAction) {
        document.getElementById('cavitation-suggestion').textContent = data.recommendedAction;
        if (data.exceedsThreshold) {
            document.getElementById('cavitation-recommendation').classList.add('alert');
        } else {
            document.getElementById('cavitation-recommendation').classList.remove('alert');
        }
    } else {
        document.getElementById('cavitation-suggestion').textContent = '当前空化强度在正常范围内';
        document.getElementById('cavitation-recommendation').classList.remove('alert');
    }

    if (data.demodulatedSpectrum) {
        if (!cavitationSpectrumChart) {
            cavitationSpectrumChart = new SimpleChart('cavitation-spectrum');
        }
        cavitationSpectrumChart.drawCavitationSpectrum(data.demodulatedSpectrum, data.intensityLevel || 0);
    }
}

function renderTorsionalData(data) {
    if (!data) return;

    const statusColors = ['#00ff88', '#ffff00', '#ff4444'];

    document.getElementById('inst-torque').textContent = (data.instantaneousTorque || 0).toFixed(0) + ' N·m';
    document.getElementById('osc-amplitude').textContent = (data.torqueOscillationAmplitude || 0).toFixed(0) + ' N·m';
    document.getElementById('osc-freq').textContent = (data.torqueOscillationFreq || 0).toFixed(2) + ' Hz';
    document.getElementById('vib-energy').textContent = (data.vibrationEnergy || 0).toFixed(4);

    const lifePercent = Math.max(0, 100 - (data.lifeConsumptionPercent || 0));
    document.getElementById('life-bar').style.width = lifePercent + '%';
    document.getElementById('life-bar').style.backgroundColor = lifePercent > 70 ? '#00ff88' : lifePercent > 30 ? '#ffff00' : '#ff4444';

    document.getElementById('life-consumption').textContent = (data.lifeConsumptionPercent || 0).toFixed(2) + '%';
    document.getElementById('remaining-life').textContent = ((data.estimatedRemainingLifeHours || 0) / 8760).toFixed(1) + ' 年';

    const riskLevels = ['低', '中', '高', '极高'];
    const riskColors = ['#00ff88', '#ffff00', '#ffaa00', '#ff4444'];
    const riskIndex = Math.min(Math.floor((data.lifeConsumptionPercent || 0) / 25), 3);
    document.getElementById('risk-level').textContent = riskLevels[riskIndex];
    document.getElementById('risk-level').style.color = riskColors[riskIndex];

    if (data.torqueWaveform) {
        if (!torqueWaveformChart) {
            torqueWaveformChart = new SimpleChart('torque-waveform');
        }
        torqueWaveformChart.drawTorqueWaveform({
            torqueWaveform: data.torqueWaveform,
            warningThreshold: data.warningThreshold,
            alarmThreshold: data.alarmThreshold
        });
    }
}

function renderSynergisticResult(result) {
    if (!result) return;

    document.getElementById('est-pressure-rise').textContent = ((result.estimatedPressureRise || 0) * 100).toFixed(1) + '%';
    document.getElementById('est-speed-rise').textContent = ((result.estimatedSpeedRise || 0) * 100).toFixed(1) + '%';
    document.getElementById('est-total-time').textContent = (result.estimatedTotalTime || 0).toFixed(1) + ' s';
    document.getElementById('fitness-score').textContent = (result.fitnessScore || 0).toFixed(3);

    if (result.recommendedSequence) {
        document.getElementById('synergistic-suggestion').textContent = result.recommendedSequence;
    }

    if (result.ganttTasks && result.ganttTasks.length > 0) {
        if (!ganttChart) {
            ganttChart = new GanttChart('gantt-chart');
        }
        ganttChart.setTasks(result.ganttTasks);
        ganttChart.draw();
    }
}

function renderBlackStartData(assessment) {
    if (!assessment) return;

    blackStartStatus.renderOverview('blackstart-overview', assessment);
    blackStartStatus.renderSubsystems('subsystem-grid', assessment);

    document.getElementById('startup-time').textContent = (assessment.estimatedStartupTime || 0).toFixed(0) + ' 分钟';
    document.getElementById('grid-connect-time').textContent = (assessment.estimatedGridConnectionTime || 0).toFixed(0) + ' 分钟';
    document.getElementById('full-load-time').textContent = (assessment.estimatedFullLoadTime || 0).toFixed(0) + ' 分钟';
}

window.App = {
    selectUnit: selectUnit
};

async function updateUnitData() {
    try {
        const status = await API.getUnitStatus(AppState.selectedUnitId);
        document.getElementById('selected-unit-name').textContent = status.unitName;

        const conditionBadge = document.querySelector('#unit-condition .condition-badge');
        conditionBadge.textContent = getConditionName(status.currentCondition);
        conditionBadge.className = `condition-badge ${getConditionClass(status.currentCondition)}`;

        AppState.currentValues = status.currentValues;
        profileCanvas.setCurrentValues(status.currentValues);

        renderKeyParameters(status.currentValues);

        let level1 = 0, level2 = 0, level3 = 0;
        AppState.alarms.forEach(a => {
            if (a.level === 1) level1++;
            else if (a.level === 2) level2++;
            else if (a.level === 3) level3++;
        });

        document.getElementById('alarm-level1').textContent = level1;
        document.getElementById('alarm-level2').textContent = level2;
        document.getElementById('alarm-level3').textContent = level3;

    } catch (error) {
        console.error('Failed to update unit data:', error);
    }
}

function renderKeyParameters(values) {
    const grid = document.getElementById('params-grid');
    grid.innerHTML = '';

    const keyPointIds = [1, 2, 6, 7, 11, 12, 13, 16, 17, 20, 21, 32];
    const keyValues = values.filter(v => keyPointIds.includes(v.pointId));

    keyValues.forEach(value => {
        const pointName = getPointName(value.pointId);
        const statusClass = value.status === 2 ? 'alarm' : value.status === 1 ? 'warning' : '';
        const deviationClass = value.deviationPercent >= 0.10 ? 'deviation-alarm' :
                               value.deviationPercent >= 0.05 ? 'deviation-warning' : 'deviation-normal';

        const card = document.createElement('div');
        card.className = `param-card ${statusClass}`;
        card.innerHTML = `
            <div class="param-name">${pointName}</div>
            <div class="param-value">${value.value.toFixed(2)}<span class="param-unit"></span></div>
            <div class="param-deviation ${deviationClass}">偏离: ${(value.deviationPercent * 100).toFixed(1)}%</div>
        `;
        grid.appendChild(card);
    });
}

function getPointName(pointId) {
    const names = {
        1: '蜗壳进口压力P1',
        2: '蜗壳进口压力P2',
        6: '尾水管出口压力P1',
        7: '尾水管进口压力',
        11: '机组转速',
        12: '转速偏差',
        13: '导叶开度',
        16: '上机架振动X',
        17: '上机架振动Y',
        20: '定子温度1',
        21: '定子温度2',
        32: '有功功率'
    };
    return names[pointId] || `测点${pointId}`;
}

function getConditionName(condition) {
    const names = {
        0: '停机',
        1: '发电',
        2: '抽水',
        3: '调相'
    };
    return names[condition] || '未知';
}

function getConditionClass(condition) {
    const classes = {
        0: 'condition-stopped',
        1: 'condition-turbine',
        2: 'condition-pump',
        3: 'condition-phase'
    };
    return classes[condition] || '';
}

async function handlePointClick(point) {
    AppState.selectedPoint = point;
    await showPointDetail(point);
}

async function showPointDetail(point) {
    const panelContent = document.getElementById('panel-content');

    panelContent.innerHTML = `
        <div class="point-info">
            <h4>${point.name}</h4>
            <div class="point-meta">
                <div class="meta-item">
                    <label>当前值</label>
                    <value id="current-value">加载中...</value>
                </div>
                <div class="meta-item">
                    <label>单位</label>
                    <value>${point.unit}</value>
                </div>
                <div class="meta-item">
                    <label>稳态值</label>
                    <value>${point.steadyStateValue.toFixed(2)}</value>
                </div>
                <div class="meta-item">
                    <label>类型</label>
                    <value>${getPointTypeName(point.type)}</value>
                </div>
            </div>
            <div class="chart-container">
                <h5>波形曲线 (近30分钟)</h5>
                <canvas id="waveform-chart" class="chart-canvas"></canvas>
            </div>
            <div class="chart-container">
                <h5>频谱图 (FFT分析)</h5>
                <canvas id="spectrum-chart" class="chart-canvas"></canvas>
            </div>
        </div>
    `;

    try {
        const currentValue = AppState.currentValues.find(v => v.pointId === point.id);
        if (currentValue) {
            document.getElementById('current-value').textContent = currentValue.value.toFixed(2);
        }

        waveformChart = new SimpleChart('waveform-chart');
        spectrumChart = new SimpleChart('spectrum-chart');

        const waveform = await API.getWaveform(point.id, 30);
        waveformChart.drawWaveform(waveform, '#00d4ff');

        const spectrum = await API.getSpectrum(point.id, 1024);
        spectrumChart.drawSpectrum(spectrum, '#00ff88');

    } catch (error) {
        console.error('Failed to load point detail:', error);
        panelContent.innerHTML = '<p class="hint">加载数据失败</p>';
    }
}

function getPointTypeName(type) {
    const names = {
        0: '蜗壳压力',
        1: '尾水管压力',
        2: '转速',
        3: '导叶开度',
        4: '球阀状态',
        5: '振动',
        6: '温度',
        7: '其他'
    };
    return names[type] || '未知';
}

function closeDetailPanel() {
    const panelContent = document.getElementById('panel-content');
    panelContent.innerHTML = '<p class="hint">点击剖面图上的测点查看详细数据</p>';
    AppState.selectedPoint = null;
    profileCanvas.clearSelection();
}

async function updateAlarms() {
    try {
        const alarms = await API.getActiveAlarms();
        AppState.alarms = alarms;
        renderAlarmsBar(alarms);

        let level1 = 0, level2 = 0, level3 = 0;
        alarms.forEach(a => {
            if (a.level === 1) level1++;
            else if (a.level === 2) level2++;
            else if (a.level === 3) level3++;
        });

        document.getElementById('alarm-level1').textContent = level1;
        document.getElementById('alarm-level2').textContent = level2;
        document.getElementById('alarm-level3').textContent = level3;

    } catch (error) {
        console.error('Failed to update alarms:', error);
    }
}

function renderAlarmsBar(alarms) {
    const bar = document.getElementById('alarms-bar');
    bar.innerHTML = '';

    alarms.slice(0, 10).forEach(alarm => {
        const item = document.createElement('div');
        item.className = `alarm-item level${alarm.level}`;
        item.innerHTML = `
            <strong>${getAlarmLevelName(alarm.level)}</strong>
            ${alarm.pointName || ''}: ${alarm.description}
        `;
        bar.appendChild(item);
    });

    if (alarms.length === 0) {
        bar.innerHTML = '<div style="color: #666; padding: 8px;">当前无活动告警</div>';
    }
}

function getAlarmLevelName(level) {
    const names = { 1: '一级', 2: '二级', 3: '三级' };
    return names[level] || '未知';
}

document.addEventListener('DOMContentLoaded', initApp);
