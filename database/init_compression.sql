ALTER TABLE measurement_data SET (
    timescaledb.compress,
    timescaledb.compress_segmentby = 'point_id',
    timescaledb.compress_orderby = 'timestamp DESC'
);

SELECT add_compression_policy('measurement_data', INTERVAL '7 days');

SELECT add_retention_policy('measurement_data', INTERVAL '90 days');

ALTER TABLE alarm_events SET (
    timescaledb.compress,
    timescaledb.compress_segmentby = 'unit_id',
    timescaledb.compress_orderby = 'start_time DESC'
);

SELECT add_compression_policy('alarm_events', INTERVAL '30 days');

SELECT add_retention_policy('alarm_events', INTERVAL '365 days');

ALTER TABLE transient_analysis_results SET (
    timescaledb.compress,
    timescaledb.compress_segmentby = 'unit_id',
    timescaledb.compress_orderby = 'analysis_time DESC'
);

SELECT add_compression_policy('transient_analysis_results', INTERVAL '30 days');

SELECT add_continuous_aggregate_policy('current_values',
    start_offset => INTERVAL '1 hour',
    end_offset => INTERVAL '5 minutes',
    schedule_interval => INTERVAL '5 minutes');
