class SimpleChart {
    constructor(canvasId) {
        this.canvas = document.getElementById(canvasId);
        this.ctx = this.canvas.getContext('2d');
    }

    resize() {
        const rect = this.canvas.parentElement.getBoundingClientRect();
        this.canvas.width = rect.width;
        this.canvas.height = 150;
    }

    drawWaveform(data, color = '#00d4ff') {
        this.resize();
        const ctx = this.ctx;
        const width = this.canvas.width;
        const height = this.canvas.height;

        ctx.clearRect(0, 0, width, height);

        if (!data || !data.values || data.values.length === 0) {
            ctx.fillStyle = '#666';
            ctx.font = '12px Arial';
            ctx.textAlign = 'center';
            ctx.fillText('无数据', width / 2, height / 2);
            return;
        }

        const values = data.values;
        const minVal = Math.min(...values);
        const maxVal = Math.max(...values);
        const range = maxVal - minVal || 1;

        ctx.strokeStyle = 'rgba(255, 255, 255, 0.1)';
        ctx.lineWidth = 1;
        for (let i = 0; i <= 4; i++) {
            const y = (height / 4) * i;
            ctx.beginPath();
            ctx.moveTo(0, y);
            ctx.lineTo(width, y);
            ctx.stroke();
        }

        ctx.strokeStyle = color;
        ctx.lineWidth = 2;
        ctx.beginPath();

        const stepX = width / (values.length - 1 || 1);

        values.forEach((value, i) => {
            const x = i * stepX;
            const y = height - ((value - minVal) / range) * (height - 20) - 10;

            if (i === 0) {
                ctx.moveTo(x, y);
            } else {
                ctx.lineTo(x, y);
            }
        });

        ctx.stroke();

        const gradient = ctx.createLinearGradient(0, 0, 0, height);
        gradient.addColorStop(0, color + '40');
        gradient.addColorStop(1, color + '00');
        ctx.fillStyle = gradient;
        ctx.lineTo(width, height);
        ctx.lineTo(0, height);
        ctx.closePath();
        ctx.fill();

        ctx.fillStyle = '#aaa';
        ctx.font = '10px Arial';
        ctx.textAlign = 'left';
        ctx.fillText(maxVal.toFixed(2), 5, 15);
        ctx.textAlign = 'left';
        ctx.fillText(minVal.toFixed(2), 5, height - 5);
    }

    drawSpectrum(data, color = '#00ff88') {
        this.resize();
        const ctx = this.ctx;
        const width = this.canvas.width;
        const height = this.canvas.height;

        ctx.clearRect(0, 0, width, height);

        if (!data || !data.amplitudes || data.amplitudes.length === 0) {
            ctx.fillStyle = '#666';
            ctx.font = '12px Arial';
            ctx.textAlign = 'center';
            ctx.fillText('无数据', width / 2, height / 2);
            return;
        }

        const amplitudes = data.amplitudes.slice(0, data.amplitudes.length / 2);
        const frequencies = data.frequencies.slice(0, data.frequencies.length / 2);
        
        const maxAmp = Math.max(...amplitudes) || 1;

        ctx.strokeStyle = 'rgba(255, 255, 255, 0.1)';
        ctx.lineWidth = 1;
        for (let i = 0; i <= 4; i++) {
            const y = (height / 4) * i;
            ctx.beginPath();
            ctx.moveTo(0, y);
            ctx.lineTo(width, y);
            ctx.stroke();
        }

        const barWidth = width / amplitudes.length;
        amplitudes.forEach((amp, i) => {
            const x = i * barWidth;
            const barHeight = (amp / maxAmp) * (height - 20);

            const gradient = ctx.createLinearGradient(x, height, x, height - barHeight);
            gradient.addColorStop(0, color + '40');
            gradient.addColorStop(1, color);
            ctx.fillStyle = gradient;
            ctx.fillRect(x, height - barHeight, barWidth - 1, barHeight);
        });

        ctx.fillStyle = '#aaa';
        ctx.font = '10px Arial';
        ctx.textAlign = 'left';
        ctx.fillText(`主频: ${data.dominantFrequency.toFixed(2)} Hz`, 5, 15);
        ctx.fillText(`幅值: ${data.dominantAmplitude.toFixed(4)}`, 5, 30);
    }

    drawCavitationSpectrum(data, intensityLevel = 0) {
        this.resize();
        const ctx = this.ctx;
        const width = this.canvas.width;
        const height = this.canvas.height;

        ctx.clearRect(0, 0, width, height);

        if (!data || !data.amplitudes || data.amplitudes.length === 0) {
            ctx.fillStyle = '#666';
            ctx.font = '12px Arial';
            ctx.textAlign = 'center';
            ctx.fillText('无解调频谱数据', width / 2, height / 2);
            return;
        }

        const amplitudes = data.amplitudes.slice(0, data.amplitudes.length / 2);
        const frequencies = data.frequencies.slice(0, data.frequencies.length / 2);
        
        const maxAmp = Math.max(...amplitudes) || 1;

        const levelColors = ['#00ff88', '#ffff00', '#ffaa00', '#ff4444', '#ff0000'];
        const levelNames = ['无', '轻微', '中度', '严重', '危急'];
        const baseColor = levelColors[Math.min(intensityLevel, 4)];

        ctx.strokeStyle = 'rgba(255, 255, 255, 0.1)';
        ctx.lineWidth = 1;
        for (let i = 0; i <= 4; i++) {
            const y = (height / 4) * i;
            ctx.beginPath();
            ctx.moveTo(0, y);
            ctx.lineTo(width, y);
            ctx.stroke();
        }

        const barWidth = width / amplitudes.length;
        amplitudes.forEach((amp, i) => {
            const x = i * barWidth;
            const barHeight = (amp / maxAmp) * (height - 30);
            const freq = frequencies[i];

            const intensity = amp / maxAmp;
            const gradient = ctx.createLinearGradient(x, height, x, height - barHeight);
            gradient.addColorStop(0, baseColor + '20');
            gradient.addColorStop(1, intensity > 0.7 ? baseColor : 
                                   intensity > 0.4 ? '#00d4ff' : '#00ff88');
            ctx.fillStyle = gradient;
            ctx.fillRect(x, height - barHeight, barWidth - 1, barHeight);
        });

        if (data.cavitationCharacteristicFreq) {
            const targetFreq = data.cavitationCharacteristicFreq;
            const freqStep = frequencies[1] - frequencies[0];
            const targetIndex = Math.floor(targetFreq / freqStep);
            if (targetIndex >= 0 && targetIndex < amplitudes.length) {
                const targetX = targetIndex * barWidth + barWidth / 2;
                const targetHeight = (amplitudes[targetIndex] / maxAmp) * (height - 30);

                ctx.strokeStyle = '#ff0000';
                ctx.lineWidth = 2;
                ctx.setLineDash([5, 5]);
                ctx.beginPath();
                ctx.moveTo(targetX, height - 5);
                ctx.lineTo(targetX, height - targetHeight - 25);
                ctx.stroke();
                ctx.setLineDash([]);

                ctx.fillStyle = '#ff0000';
                ctx.beginPath();
                ctx.moveTo(targetX, height - targetHeight - 30);
                ctx.lineTo(targetX - 8, height - targetHeight - 40);
                ctx.lineTo(targetX + 8, height - targetHeight - 40);
                ctx.closePath();
                ctx.fill();

                ctx.fillStyle = '#ff0000';
                ctx.font = 'bold 10px Arial';
                ctx.textAlign = 'center';
                ctx.fillText(`空化特征频率 ${targetFreq.toFixed(0)} Hz`, targetX, height - targetHeight - 45);
            }
        }

        ctx.fillStyle = '#aaa';
        ctx.font = '10px Arial';
        ctx.textAlign = 'left';
        ctx.fillText(`空化等级: ${levelNames[Math.min(intensityLevel, 4)]}`, 5, 15);
        if (data.modulationIndex !== undefined) {
            ctx.fillText(`调制指数: ${data.modulationIndex.toFixed(3)}`, 5, 30);
        }
        if (data.dominantFrequency !== undefined) {
            ctx.fillText(`主频: ${data.dominantFrequency.toFixed(2)} Hz`, 150, 15);
        }

        const xLabels = [0, Math.floor(frequencies.length / 4), Math.floor(frequencies.length / 2),
                         Math.floor(frequencies.length * 3 / 4), frequencies.length - 1];
        ctx.textAlign = 'center';
        xLabels.forEach(i => {
            const x = i * barWidth + barWidth / 2;
            ctx.fillText(`${frequencies[i].toFixed(0)}Hz`, x, height - 2);
        });
    }

    drawTorqueWaveform(data) {
        this.resize();
        const ctx = this.ctx;
        const width = this.canvas.width;
        const height = this.canvas.height;

        ctx.clearRect(0, 0, width, height);

        if (!data || !data.torqueWaveform || data.torqueWaveform.length === 0) {
            ctx.fillStyle = '#666';
            ctx.font = '12px Arial';
            ctx.textAlign = 'center';
            ctx.fillText('无扭矩波形数据', width / 2, height / 2);
            return;
        }

        const values = data.torqueWaveform;
        const minVal = Math.min(...values);
        const maxVal = Math.max(...values);
        const range = maxVal - minVal || 1;

        ctx.strokeStyle = 'rgba(255, 255, 255, 0.1)';
        ctx.lineWidth = 1;
        for (let i = 0; i <= 4; i++) {
            const y = (height / 4) * i;
            ctx.beginPath();
            ctx.moveTo(0, y);
            ctx.lineTo(width, y);
            ctx.stroke();
        }

        if (data.warningThreshold) {
            const warningY = height - ((data.warningThreshold - minVal) / range) * (height - 20) - 10;
            ctx.strokeStyle = 'rgba(255, 170, 0, 0.5)';
            ctx.lineWidth = 1;
            ctx.setLineDash([5, 5]);
            ctx.beginPath();
            ctx.moveTo(0, warningY);
            ctx.lineTo(width, warningY);
            ctx.stroke();
            ctx.setLineDash([]);
            ctx.fillStyle = '#ffaa00';
            ctx.font = '9px Arial';
            ctx.textAlign = 'left';
            ctx.fillText('告警阈值', 5, warningY - 2);
        }

        if (data.alarmThreshold) {
            const alarmY = height - ((data.alarmThreshold - minVal) / range) * (height - 20) - 10;
            ctx.strokeStyle = 'rgba(255, 68, 68, 0.5)';
            ctx.lineWidth = 1;
            ctx.setLineDash([5, 5]);
            ctx.beginPath();
            ctx.moveTo(0, alarmY);
            ctx.lineTo(width, alarmY);
            ctx.stroke();
            ctx.setLineDash([]);
            ctx.fillStyle = '#ff4444';
            ctx.font = '9px Arial';
            ctx.textAlign = 'left';
            ctx.fillText('极限阈值', 5, alarmY - 2);
        }

        ctx.strokeStyle = '#ff6b6b';
        ctx.lineWidth = 2;
        ctx.beginPath();

        const stepX = width / (values.length - 1 || 1);

        values.forEach((value, i) => {
            const x = i * stepX;
            const y = height - ((value - minVal) / range) * (height - 20) - 10;

            if (i === 0) {
                ctx.moveTo(x, y);
            } else {
                ctx.lineTo(x, y);
            }
        });

        ctx.stroke();

        const gradient = ctx.createLinearGradient(0, 0, 0, height);
        gradient.addColorStop(0, '#ff6b6b40');
        gradient.addColorStop(1, '#ff6b6b00');
        ctx.fillStyle = gradient;
        ctx.lineTo(width, height);
        ctx.lineTo(0, height);
        ctx.closePath();
        ctx.fill();

        ctx.fillStyle = '#aaa';
        ctx.font = '10px Arial';
        ctx.textAlign = 'left';
        ctx.fillText(`峰值: ${maxVal.toFixed(0)} N·m`, 5, 15);
        ctx.fillText(`谷值: ${minVal.toFixed(0)} N·m`, 5, height - 5);
    }
}
