class ThumbnailGrid {
    constructor(containerId) {
        this.container = document.getElementById(containerId);
        this.units = [];
        this.selectedUnitId = null;
        this.onUnitSelect = null;
    }

    setUnits(units) {
        this.units = units;
        this.render();
    }

    setSelectedUnit(unitId) {
        this.selectedUnitId = unitId;
        this.render();
    }

    getConditionName(condition) {
        const names = {
            0: '停机',
            1: '发电',
            2: '抽水',
            3: '调相'
        };
        return names[condition] || '未知';
    }

    getConditionClass(condition) {
        const classes = {
            0: 'condition-stopped',
            1: 'condition-turbine',
            2: 'condition-pump',
            3: 'condition-phase'
        };
        return classes[condition] || '';
    }

    render() {
        this.container.innerHTML = '';

        this.units.forEach(unit => {
            const card = document.createElement('div');
            card.className = `unit-card ${unit.id === this.selectedUnitId ? 'selected' : ''}`;
            card.onclick = () => this.handleUnitClick(unit.id);

            const conditionClass = this.getConditionClass(unit.currentCondition);
            const conditionName = this.getConditionName(unit.currentCondition);

            const miniCanvas = this.createMiniCanvas(unit);

            card.innerHTML = `
                <h3>${unit.name}</h3>
                <div class="status">
                    <span class="condition-tag ${conditionClass}">${conditionName}</span>
                    <span>${unit.isInTransition ? '过渡中...' : '稳定运行'}</span>
                </div>
            `;

            card.insertBefore(miniCanvas, card.firstChild.nextSibling);
            this.container.appendChild(card);
        });
    }

    createMiniCanvas(unit) {
        const canvas = document.createElement('canvas');
        canvas.width = 140;
        canvas.height = 90;
        canvas.className = 'unit-thumbnail';

        const ctx = canvas.getContext('2d');
        this.drawMiniDiagram(ctx, unit);

        return canvas;
    }

    drawMiniDiagram(ctx, unit) {
        const width = 140;
        const height = 90;
        const centerX = width / 2;
        const centerY = height / 2;

        ctx.clearRect(0, 0, width, height);

        const gradient = ctx.createLinearGradient(0, 0, 0, height);
        gradient.addColorStop(0, '#0a1628');
        gradient.addColorStop(1, '#1a2d4a');
        ctx.fillStyle = gradient;
        ctx.fillRect(0, 0, width, height);

        const statusColor = this.getStatusColor(unit);

        ctx.strokeStyle = '#00d4ff';
        ctx.fillStyle = 'rgba(0, 212, 255, 0.15)';
        ctx.lineWidth = 1.5;

        ctx.beginPath();
        ctx.moveTo(20, 20);
        ctx.quadraticCurveTo(35, 10, 50, 15);
        ctx.lineTo(65, 25);
        ctx.quadraticCurveTo(centerX, 18, 75, 25);
        ctx.lineTo(90, 15);
        ctx.quadraticCurveTo(105, 10, 120, 20);
        ctx.lineTo(120, 35);
        ctx.lineTo(20, 35);
        ctx.closePath();
        ctx.fill();
        ctx.stroke();

        ctx.fillStyle = 'rgba(0, 255, 136, 0.15)';
        ctx.strokeStyle = '#00ff88';
        ctx.beginPath();
        ctx.moveTo(50, 65);
        ctx.quadraticCurveTo(centerX, 80, 90, 65);
        ctx.lineTo(90, 80);
        ctx.quadraticCurveTo(centerX, 90, 50, 80);
        ctx.closePath();
        ctx.fill();
        ctx.stroke();

        ctx.beginPath();
        ctx.ellipse(centerX, centerY, 18, 12, 0, 0, Math.PI * 2);
        ctx.fillStyle = statusColor + '40';
        ctx.strokeStyle = statusColor;
        ctx.lineWidth = 2;
        ctx.fill();
        ctx.stroke();

        ctx.fillStyle = statusColor;
        ctx.beginPath();
        ctx.arc(centerX, centerY, 5, 0, Math.PI * 2);
        ctx.fill();

        ctx.fillStyle = '#ffffff';
        ctx.font = '8px Arial';
        ctx.textAlign = 'center';
        ctx.fillText(unit.name, centerX, height - 3);
    }

    getStatusColor(unit) {
        if (unit.isInTransition) return '#ffaa00';
        switch (unit.currentCondition) {
            case 0: return '#666666';
            case 1: return '#00ff88';
            case 2: return '#00d4ff';
            case 3: return '#ffaa00';
            default: return '#666666';
        }
    }

    handleUnitClick(unitId) {
        if (this.selectedUnitId === unitId) return;

        this.selectedUnitId = unitId;
        this.render();

        if (this.onUnitSelect) {
            this.onUnitSelect(unitId);
        }
    }

    updateUnitStatus(unitId, isInTransition, condition) {
        const unit = this.units.find(u => u.id === unitId);
        if (unit) {
            unit.isInTransition = isInTransition;
            unit.currentCondition = condition;
            this.render();
        }
    }

    destroy() {
        this.container.innerHTML = '';
        this.units = [];
    }
}
