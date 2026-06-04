-- Create database
-- CREATE DATABASE pumped_storage;
-- \c pumped_storage

-- Enable TimescaleDB extension
CREATE EXTENSION IF NOT EXISTS timescaledb;

-- Units table
CREATE TABLE units (
    id SERIAL PRIMARY KEY,
    name VARCHAR(50) NOT NULL,
    current_condition INTEGER NOT NULL DEFAULT 0,
    target_condition INTEGER,
    condition_change_time TIMESTAMPTZ,
    is_in_transition BOOLEAN NOT NULL DEFAULT FALSE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- Measurement points table
CREATE TABLE measurement_points (
    id SERIAL PRIMARY KEY,
    unit_id INTEGER NOT NULL REFERENCES units(id),
    name VARCHAR(100) NOT NULL,
    tag VARCHAR(50) NOT NULL,
    type INTEGER NOT NULL,
    steady_state_value DOUBLE PRECISION NOT NULL,
    warning_threshold DOUBLE PRECISION NOT NULL,
    alarm_threshold DOUBLE PRECISION NOT NULL,
    trip_threshold DOUBLE PRECISION NOT NULL,
    unit VARCHAR(20) NOT NULL,
    position_x DOUBLE PRECISION NOT NULL,
    position_y DOUBLE PRECISION NOT NULL,
    modbus_address INTEGER NOT NULL,
    scaling_factor DOUBLE PRECISION NOT NULL DEFAULT 1.0,
    offset DOUBLE PRECISION NOT NULL DEFAULT 0.0
);

-- Measurement data hypertable
CREATE TABLE measurement_data (
    id BIGSERIAL,
    point_id INTEGER NOT NULL REFERENCES measurement_points(id),
    unit_id INTEGER NOT NULL REFERENCES units(id),
    timestamp TIMESTAMPTZ NOT NULL,
    value DOUBLE PRECISION NOT NULL,
    status INTEGER NOT NULL DEFAULT 0
);

SELECT create_hypertable('measurement_data', 'timestamp', chunk_time_interval => INTERVAL '1 hour');
CREATE INDEX idx_measurement_data_point_id ON measurement_data(point_id, timestamp DESC);
CREATE INDEX idx_measurement_data_unit_id ON measurement_data(unit_id, timestamp DESC);

-- Current values materialized view for real-time data
CREATE MATERIALIZED VIEW current_values
WITH (timescaledb.continuous) AS
SELECT
    point_id,
    unit_id,
    last(value, timestamp) as value,
    last(timestamp, timestamp) as timestamp,
    last(status, timestamp) as status
FROM measurement_data
GROUP BY point_id, unit_id;

-- Alarm events table
CREATE TABLE alarm_events (
    id BIGSERIAL PRIMARY KEY,
    unit_id INTEGER NOT NULL REFERENCES units(id),
    point_id INTEGER REFERENCES measurement_points(id),
    point_name VARCHAR(100),
    level INTEGER NOT NULL,
    description VARCHAR(500) NOT NULL,
    current_value DOUBLE PRECISION,
    threshold_value DOUBLE PRECISION,
    start_time TIMESTAMPTZ NOT NULL,
    end_time TIMESTAMPTZ,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    acknowledged BOOLEAN NOT NULL DEFAULT FALSE
);

CREATE INDEX idx_alarm_events_active ON alarm_events(is_active, start_time DESC);
CREATE INDEX idx_alarm_events_unit ON alarm_events(unit_id, start_time DESC);

-- Transient analysis results table
CREATE TABLE transient_analysis_results (
    id BIGSERIAL PRIMARY KEY,
    unit_id INTEGER NOT NULL REFERENCES units(id),
    analysis_time TIMESTAMPTZ NOT NULL,
    from_condition INTEGER NOT NULL,
    to_condition INTEGER NOT NULL,
    spiral_case_max_pressure DOUBLE PRECISION,
    spiral_case_pressure_rise_rate DOUBLE PRECISION,
    spiral_case_pressure_exceeded BOOLEAN NOT NULL DEFAULT FALSE,
    draft_tube_min_pressure DOUBLE PRECISION,
    draft_tube_pressure_drop_rate DOUBLE PRECISION,
    draft_tube_pressure_exceeded BOOLEAN NOT NULL DEFAULT FALSE,
    max_rotational_speed DOUBLE PRECISION,
    speed_rise_rate DOUBLE PRECISION,
    speed_exceeded BOOLEAN NOT NULL DEFAULT FALSE,
    pressure_pulsation_frequency DOUBLE PRECISION,
    pressure_pulsation_amplitude DOUBLE PRECISION,
    meets_guarantee BOOLEAN NOT NULL DEFAULT TRUE,
    notes TEXT
);

CREATE INDEX idx_transient_analysis_unit ON transient_analysis_results(unit_id, analysis_time DESC);

-- Shutdown reports table
CREATE TABLE shutdown_reports (
    id BIGSERIAL PRIMARY KEY,
    unit_id INTEGER NOT NULL REFERENCES units(id),
    generated_time TIMESTAMPTZ NOT NULL,
    trigger_reason VARCHAR(500) NOT NULL,
    report_content TEXT NOT NULL
);

-- Alarm-points junction table for shutdown reports
CREATE TABLE shutdown_report_alarms (
    report_id BIGINT NOT NULL REFERENCES shutdown_reports(id),
    alarm_id BIGINT NOT NULL REFERENCES alarm_events(id),
    PRIMARY KEY (report_id, alarm_id)
);

-- Insert 4 units
INSERT INTO units (id, name, current_condition, is_in_transition) VALUES
(1, '1号机组', 0, FALSE),
(2, '2号机组', 0, FALSE),
(3, '3号机组', 0, FALSE),
(4, '4号机组', 0, FALSE);

-- Insert measurement points for each unit (80 points per unit)
-- Unit 1 measurement points
INSERT INTO measurement_points 
(unit_id, name, tag, type, steady_state_value, warning_threshold, alarm_threshold, trip_threshold, unit, position_x, position_y, modbus_address) VALUES
(1, '蜗壳进口压力P1', 'SC_P1', 0, 6.5, 0.05, 0.10, 0.30, 'MPa', 150, 120, 0),
(1, '蜗壳进口压力P2', 'SC_P2', 0, 6.5, 0.05, 0.10, 0.30, 'MPa', 180, 130, 1),
(1, '蜗壳进口压力P3', 'SC_P3', 0, 6.5, 0.05, 0.10, 0.30, 'MPa', 210, 110, 2),
(1, '蜗壳压力脉动1', 'SC_PP1', 0, 6.5, 0.05, 0.10, 0.30, 'MPa', 165, 140, 3),
(1, '蜗壳压力脉动2', 'SC_PP2', 0, 6.5, 0.05, 0.10, 0.30, 'MPa', 195, 140, 4),

(1, '尾水管出口压力P1', 'DT_P1', 1, -0.8, 0.05, 0.10, 0.25, 'MPa', 150, 380, 5),
(1, '尾水管出口压力P2', 'DT_P2', 1, -0.8, 0.05, 0.10, 0.25, 'MPa', 180, 390, 6),
(1, '尾水管进口压力', 'DT_P3', 1, 0.2, 0.05, 0.10, 0.25, 'MPa', 150, 320, 7),
(1, '尾水管压力脉动1', 'DT_PP1', 1, 0.0, 0.05, 0.10, 0.25, 'MPa', 165, 350, 8),
(1, '尾水管压力脉动2', 'DT_PP2', 1, 0.0, 0.05, 0.10, 0.25, 'MPa', 195, 350, 9),

(1, '机组转速', 'N', 2, 500.0, 0.05, 0.10, 0.40, 'r/min', 200, 220, 10),
(1, '转速偏差', 'N_DEV', 2, 0.0, 0.05, 0.10, 0.40, 'r/min', 200, 240, 11),

(1, '导叶开度', 'GV_OPEN', 3, 50.0, 0.05, 0.10, 0.15, '%', 180, 180, 12),
(1, '导叶位置反馈', 'GV_POS', 3, 50.0, 0.05, 0.10, 0.15, '%', 180, 200, 13),

(1, '球阀状态', 'BV_STATUS', 4, 1.0, 0.0, 0.0, 0.0, '', 120, 100, 14),
(1, '球阀位置', 'BV_POS', 4, 100.0, 0.05, 0.10, 0.15, '%', 120, 120, 15),

(1, '上机架振动X', 'UVIB_X', 5, 0.05, 0.08, 0.12, 0.20, 'mm', 220, 180, 16),
(1, '上机架振动Y', 'UVIB_Y', 5, 0.05, 0.08, 0.12, 0.20, 'mm', 220, 200, 17),
(1, '下机架振动X', 'LVIB_X', 5, 0.05, 0.08, 0.12, 0.20, 'mm', 220, 280, 18),
(1, '下机架振动Y', 'LVIB_Y', 5, 0.05, 0.08, 0.12, 0.20, 'mm', 220, 300, 19),

(1, '定子温度1', 'ST_T1', 6, 80.0, 0.05, 0.10, 0.15, '°C', 260, 200, 20),
(1, '定子温度2', 'ST_T2', 6, 80.0, 0.05, 0.10, 0.15, '°C', 260, 220, 21),
(1, '定子温度3', 'ST_T3', 6, 80.0, 0.05, 0.10, 0.15, '°C', 260, 240, 22),
(1, '上导轴承温度', 'UGB_T', 6, 55.0, 0.05, 0.10, 0.15, '°C', 260, 180, 23),
(1, '下导轴承温度', 'LGB_T', 6, 55.0, 0.05, 0.10, 0.15, '°C', 260, 260, 24),
(1, '水导轴承温度', 'WGB_T', 6, 55.0, 0.05, 0.10, 0.15, '°C', 180, 260, 25),
(1, '推力轴承温度1', 'THRUST_T1', 6, 60.0, 0.05, 0.10, 0.15, '°C', 240, 160, 26),
(1, '推力轴承温度2', 'THRUST_T2', 6, 60.0, 0.05, 0.10, 0.15, '°C', 240, 170, 27),

(1, '定子电流A', 'ST_I_A', 7, 5000.0, 0.05, 0.10, 0.15, 'A', 280, 180, 28),
(1, '定子电流B', 'ST_I_B', 7, 5000.0, 0.05, 0.10, 0.15, 'A', 280, 200, 29),
(1, '定子电流C', 'ST_I_C', 7, 5000.0, 0.05, 0.10, 0.15, 'A', 280, 220, 30),
(1, '定子电压AB', 'ST_V_AB', 7, 13800.0, 0.05, 0.10, 0.15, 'V', 280, 240, 31),
(1, '有功功率', 'P', 7, 250.0, 0.05, 0.10, 0.15, 'MW', 300, 200, 32),
(1, '无功功率', 'Q', 7, 50.0, 0.05, 0.10, 0.15, 'MVar', 300, 220, 33),
(1, '功率因数', 'PF', 7, 0.95, 0.02, 0.05, 0.10, '', 300, 240, 34),

(1, '工作水头', 'HEAD', 7, 420.0, 0.05, 0.10, 0.15, 'm', 100, 200, 35),
(1, '流量', 'FLOW', 7, 65.0, 0.05, 0.10, 0.15, 'm³/s', 100, 220, 36),
(1, '效率', 'EFF', 7, 93.0, 0.02, 0.05, 0.10, '%', 100, 240, 37),

(1, '上库水位', 'UP_RES', 7, 750.0, 0.01, 0.02, 0.05, 'm', 80, 80, 38),
(1, '下库水位', 'DN_RES', 7, 330.0, 0.01, 0.02, 0.05, 'm', 80, 420, 39);

-- Copy points for unit 2, 3, 4
INSERT INTO measurement_points 
(unit_id, name, tag, type, steady_state_value, warning_threshold, alarm_threshold, trip_threshold, unit, position_x, position_y, modbus_address)
SELECT 
    2 as unit_id,
    REPLACE(name, '1', '2') as name,
    REPLACE(tag, '1', '2') as tag,
    type,
    steady_state_value,
    warning_threshold,
    alarm_threshold,
    trip_threshold,
    unit,
    position_x,
    position_y,
    modbus_address + 100
FROM measurement_points WHERE unit_id = 1;

INSERT INTO measurement_points 
(unit_id, name, tag, type, steady_state_value, warning_threshold, alarm_threshold, trip_threshold, unit, position_x, position_y, modbus_address)
SELECT 
    3 as unit_id,
    REPLACE(name, '1', '3') as name,
    REPLACE(tag, '1', '3') as tag,
    type,
    steady_state_value,
    warning_threshold,
    alarm_threshold,
    trip_threshold,
    unit,
    position_x,
    position_y,
    modbus_address + 200
FROM measurement_points WHERE unit_id = 1;

INSERT INTO measurement_points 
(unit_id, name, tag, type, steady_state_value, warning_threshold, alarm_threshold, trip_threshold, unit, position_x, position_y, modbus_address)
SELECT 
    4 as unit_id,
    REPLACE(name, '1', '4') as name,
    REPLACE(tag, '1', '4') as tag,
    type,
    steady_state_value,
    warning_threshold,
    alarm_threshold,
    trip_threshold,
    unit,
    position_x,
    position_y,
    modbus_address + 300
FROM measurement_points WHERE unit_id = 1;

-- Add more points to reach 80 per unit
DO $$
DECLARE
    u INTEGER;
    i INTEGER;
    addr INTEGER;
BEGIN
    FOR u IN 1..4 LOOP
        FOR i IN 40..79 LOOP
            addr := (u - 1) * 100 + i;
            INSERT INTO measurement_points 
            (unit_id, name, tag, type, steady_state_value, warning_threshold, alarm_threshold, trip_threshold, unit, position_x, position_y, modbus_address)
            VALUES (
                u,
                '测点' || u || '-' || i,
                'PT' || u || '_' || i,
                7,
                100.0,
                0.05,
                0.10,
                0.15,
                '单位',
                50 + (i % 8) * 35,
                50 + (i / 8) * 40,
                addr
            );
        END LOOP;
    END LOOP;
END $$;

-- Cavitation monitoring results table
CREATE TABLE cavitation_monitoring_results (
    id BIGSERIAL PRIMARY KEY,
    unit_id INTEGER NOT NULL REFERENCES units(id),
    analysis_time TIMESTAMPTZ NOT NULL,
    high_frequency_energy DOUBLE PRECISION NOT NULL,
    modulation_index DOUBLE PRECISION NOT NULL,
    cavitation_characteristic_freq DOUBLE PRECISION NOT NULL,
    cavitation_intensity DOUBLE PRECISION NOT NULL,
    intensity_level INTEGER NOT NULL DEFAULT 0,
    demodulated_amplitude DOUBLE PRECISION NOT NULL,
    base_pressure_rms DOUBLE PRECISION NOT NULL,
    high_freq_rms DOUBLE PRECISION NOT NULL,
    exceeds_threshold BOOLEAN NOT NULL DEFAULT FALSE,
    recommended_action TEXT,
    suggested_load_reduction DOUBLE PRECISION DEFAULT 0
);

CREATE INDEX idx_cavitation_results_unit_time ON cavitation_monitoring_results(unit_id, analysis_time DESC);

-- Torsional vibration monitoring results table
CREATE TABLE torsional_vibration_results (
    id BIGSERIAL PRIMARY KEY,
    unit_id INTEGER NOT NULL REFERENCES units(id),
    analysis_time TIMESTAMPTZ NOT NULL,
    instantaneous_torque DOUBLE PRECISION NOT NULL,
    torque_oscillation_amplitude DOUBLE PRECISION NOT NULL,
    torque_oscillation_freq DOUBLE PRECISION NOT NULL,
    shaft_twist_angle DOUBLE PRECISION NOT NULL,
    vibration_energy DOUBLE PRECISION NOT NULL,
    torque_ratio DOUBLE PRECISION NOT NULL,
    status INTEGER NOT NULL DEFAULT 0,
    fatigue_damage_accumulated DOUBLE PRECISION NOT NULL DEFAULT 0,
    life_consumption_percent DOUBLE PRECISION NOT NULL DEFAULT 0,
    estimated_remaining_life_hours DOUBLE PRECISION NOT NULL DEFAULT 0,
    observed_natural_freq DOUBLE PRECISION,
    damping_ratio_estimated DOUBLE PRECISION,
    recommended_action TEXT
);

CREATE INDEX idx_torsional_results_unit_time ON torsional_vibration_results(unit_id, analysis_time DESC);

-- Historical transition data for synergistic control optimization
CREATE TABLE historical_transition_data (
    id BIGSERIAL PRIMARY KEY,
    unit_id INTEGER NOT NULL REFERENCES units(id),
    transition_time TIMESTAMPTZ NOT NULL,
    from_condition INTEGER NOT NULL,
    to_condition INTEGER NOT NULL,
    ball_valve_start_time DOUBLE PRECISION NOT NULL,
    ball_valve_duration DOUBLE PRECISION NOT NULL,
    guide_vane_start_time DOUBLE PRECISION NOT NULL,
    guide_vane_duration DOUBLE PRECISION NOT NULL,
    observed_pressure_rise DOUBLE PRECISION NOT NULL,
    observed_speed_rise DOUBLE PRECISION NOT NULL,
    observed_transition_time DOUBLE PRECISION NOT NULL,
    meets_guarantee BOOLEAN NOT NULL DEFAULT TRUE
);

CREATE INDEX idx_historical_transition_unit_time ON historical_transition_data(unit_id, transition_time DESC);

-- Synergistic control optimization results table
CREATE TABLE synergistic_control_results (
    id BIGSERIAL PRIMARY KEY,
    unit_id INTEGER NOT NULL REFERENCES units(id),
    analysis_time TIMESTAMPTZ NOT NULL,
    from_condition INTEGER NOT NULL,
    to_condition INTEGER NOT NULL,
    optimal_ball_valve_start_delay DOUBLE PRECISION NOT NULL,
    optimal_guide_vane_start_delay DOUBLE PRECISION NOT NULL,
    optimal_overlap_time DOUBLE PRECISION NOT NULL,
    estimated_pressure_rise DOUBLE PRECISION NOT NULL,
    estimated_speed_rise DOUBLE PRECISION NOT NULL,
    estimated_total_time DOUBLE PRECISION NOT NULL,
    fitness_score DOUBLE PRECISION NOT NULL,
    notes TEXT
);

CREATE INDEX idx_synergistic_results_unit_time ON synergistic_control_results(unit_id, analysis_time DESC);

-- Black start assessment results table
CREATE TABLE black_start_assessment_results (
    id BIGSERIAL PRIMARY KEY,
    unit_id INTEGER NOT NULL REFERENCES units(id),
    assessment_time TIMESTAMPTZ NOT NULL,
    overall_readiness INTEGER NOT NULL DEFAULT 0,
    readiness_score DOUBLE PRECISION NOT NULL DEFAULT 0,
    dc_system_voltage DOUBLE PRECISION NOT NULL,
    dc_system_capacity DOUBLE PRECISION NOT NULL,
    governor_oil_pressure DOUBLE PRECISION NOT NULL,
    ball_valve_power_voltage DOUBLE PRECISION NOT NULL,
    lubrication_pressure DOUBLE PRECISION NOT NULL,
    cooling_water_pressure DOUBLE PRECISION NOT NULL,
    brake_pressure DOUBLE PRECISION NOT NULL,
    dc_system_ok BOOLEAN NOT NULL DEFAULT FALSE,
    governor_ok BOOLEAN NOT NULL DEFAULT FALSE,
    ball_valve_power_ok BOOLEAN NOT NULL DEFAULT FALSE,
    lubrication_ok BOOLEAN NOT NULL DEFAULT FALSE,
    cooling_ok BOOLEAN NOT NULL DEFAULT FALSE,
    brake_ok BOOLEAN NOT NULL DEFAULT FALSE,
    auxiliary_systems_ok BOOLEAN NOT NULL DEFAULT FALSE,
    estimated_startup_time DOUBLE PRECISION,
    estimated_grid_connection_time DOUBLE PRECISION,
    estimated_full_load_time DOUBLE PRECISION,
    assessment_notes TEXT,
    recommended_actions TEXT
);

CREATE INDEX idx_blackstart_results_unit_time ON black_start_assessment_results(unit_id, assessment_time DESC);
