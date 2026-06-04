const API_BASE = '/api';

const API = {
    async getUnits() {
        const response = await fetch(`${API_BASE}/units`);
        return response.json();
    },

    async getUnitStatus(unitId) {
        const response = await fetch(`${API_BASE}/units/${unitId}/status`);
        return response.json();
    },

    async getUnitPoints(unitId) {
        const response = await fetch(`${API_BASE}/units/${unitId}/points`);
        return response.json();
    },

    async getUnitCurrentValues(unitId) {
        const response = await fetch(`${API_BASE}/units/${unitId}/current-values`);
        return response.json();
    },

    async getUnitAlarms(unitId) {
        const response = await fetch(`${API_BASE}/units/${unitId}/alarms`);
        return response.json();
    },

    async getActiveAlarms() {
        const response = await fetch(`${API_BASE}/alarms`);
        return response.json();
    },

    async getWaveform(pointId, minutes = 30) {
        const response = await fetch(`${API_BASE}/measurement/waveform/${pointId}?minutes=${minutes}`);
        return response.json();
    },

    async getSpectrum(pointId, samples = 1024) {
        const response = await fetch(`${API_BASE}/measurement/spectrum/${pointId}?samples=${samples}`);
        return response.json();
    },

    async acknowledgeAlarm(alarmId) {
        await fetch(`${API_BASE}/alarms/${alarmId}/acknowledge`, { method: 'POST' });
    },

    async clearAlarm(alarmId) {
        await fetch(`${API_BASE}/alarms/${alarmId}/clear`, { method: 'POST' });
    },

    cavitation: {
        async getStatus(unitId) {
            const response = await fetch(`${API_BASE}/cavitation/unit/${unitId}`);
            return response.json();
        },
        async getBubbleCloud(unitId) {
            const response = await fetch(`${API_BASE}/cavitation/unit/${unitId}/bubble-cloud`);
            return response.json();
        },
        async analyze(unitId) {
            const response = await fetch(`${API_BASE}/cavitation/unit/${unitId}/analyze`);
            return response.json();
        },
        async getHistory(unitId, limit = 100) {
            const response = await fetch(`${API_BASE}/cavitation/unit/${unitId}/history?limit=${limit}`);
            return response.json();
        }
    },

    synergistic: {
        async optimize(unitId, fromCondition, toCondition) {
            const response = await fetch(
                `${API_BASE}/synergisticcontrol/unit/${unitId}/optimize?fromCondition=${fromCondition}&toCondition=${toCondition}`
            );
            return response.json();
        },
        async getLatest(unitId) {
            const response = await fetch(`${API_BASE}/synergisticcontrol/unit/${unitId}/latest`);
            return response.json();
        },
        async getGantt(unitId) {
            const response = await fetch(`${API_BASE}/synergisticcontrol/unit/${unitId}/gantt`);
            return response.json();
        },
        async getHistory(unitId, limit = 100) {
            const response = await fetch(`${API_BASE}/synergisticcontrol/unit/${unitId}/history?limit=${limit}`);
            return response.json();
        }
    },

    torsional: {
        async getStatus(unitId) {
            const response = await fetch(`${API_BASE}/torsionalvibration/unit/${unitId}`);
            return response.json();
        },
        async analyze(unitId) {
            const response = await fetch(`${API_BASE}/torsionalvibration/unit/${unitId}/analyze`);
            return response.json();
        },
        async getLifePrediction(unitId) {
            const response = await fetch(`${API_BASE}/torsionalvibration/unit/${unitId}/life-prediction`);
            return response.json();
        },
        async getHistory(unitId, limit = 100) {
            const response = await fetch(`${API_BASE}/torsionalvibration/unit/${unitId}/history?limit=${limit}`);
            return response.json();
        },
        async resetDamage(unitId) {
            await fetch(`${API_BASE}/torsionalvibration/unit/${unitId}/reset-damage`, { method: 'POST' });
        }
    },

    blackstart: {
        async getAssessment(unitId) {
            const response = await fetch(`${API_BASE}/blackstart/unit/${unitId}`);
            return response.json();
        },
        async assess(unitId) {
            const response = await fetch(`${API_BASE}/blackstart/unit/${unitId}/assess`);
            return response.json();
        },
        async getAllStatus() {
            const response = await fetch(`${API_BASE}/blackstart/status/all`);
            return response.json();
        },
        async getHistory(unitId, limit = 50) {
            const response = await fetch(`${API_BASE}/blackstart/unit/${unitId}/history?limit=${limit}`);
            return response.json();
        },
        async simulate(unitId, params) {
            const response = await fetch(`${API_BASE}/blackstart/simulate`, {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ unitId, ...params })
            });
            return response.json();
        }
    }
};
