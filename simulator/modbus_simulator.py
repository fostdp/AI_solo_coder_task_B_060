import socket
import struct
import time
import math
import random
import threading
import json
import signal
import sys

UNIT_COUNT = 4
POINTS_PER_UNIT = 80
TOTAL_POINTS = UNIT_COUNT * POINTS_PER_UNIT
SCAN_INTERVAL_MS = 100
REGISTERS_PER_POINT = 2
TOTAL_REGISTERS = TOTAL_POINTS * REGISTERS_PER_POINT

STEADY_VALUES = {
    0: 6.5, 1: 6.5, 2: 6.5, 3: 6.5, 4: 6.5,
    5: -0.8, 6: -0.8, 7: 0.2, 8: 0.0, 9: 0.0,
    10: 500.0, 11: 0.0,
    12: 50.0, 13: 50.0,
    14: 1.0, 15: 100.0,
    16: 0.05, 17: 0.05, 18: 0.05, 19: 0.05,
    20: 80.0, 21: 80.0, 22: 80.0, 23: 55.0, 24: 55.0,
    25: 55.0, 26: 60.0, 27: 60.0,
    28: 5000.0, 29: 5000.0, 30: 5000.0, 31: 13800.0,
    32: 250.0, 33: 50.0, 34: 0.95,
    35: 420.0, 36: 65.0, 37: 93.0,
    38: 750.0, 39: 330.0,
    70: 230.0,
    71: 150.0,
    72: 16.0,
    73: 380.0,
    74: 0.35,
    75: 0.25,
    76: 0.8,
    77: 45.0,
    78: 1.0,
    79: 0.3,
    80: 380.0,
    81: 50.0,
    82: 1.0,
    83: 1.0,
}

NOISE_AMPLITUDE = {
    0: 0.05, 1: 0.05, 2: 0.05, 3: 0.08, 4: 0.08,
    5: 0.03, 6: 0.03, 7: 0.02, 8: 0.05, 9: 0.05,
    10: 2.0, 11: 0.5,
    12: 0.5, 13: 0.5,
    14: 0.0, 15: 0.2,
    16: 0.005, 17: 0.005, 18: 0.005, 19: 0.005,
    20: 0.5, 21: 0.5, 22: 0.5, 23: 0.3, 24: 0.3,
    25: 0.3, 26: 0.3, 27: 0.3,
    28: 50.0, 29: 50.0, 30: 50.0, 31: 50.0,
    32: 2.0, 33: 1.0, 34: 0.01,
    35: 0.5, 36: 0.3, 37: 0.2,
    38: 0.1, 39: 0.1,
    70: 2.0, 71: 1.0, 72: 0.2, 73: 3.0,
    74: 0.02, 75: 0.01, 76: 0.03,
    77: 1.0, 78: 0.02, 79: 0.01,
    80: 2.0, 81: 0.5, 82: 0.05, 83: 0.05,
}

PULSATION_FREQ_HZ = {
    0: 8.33, 1: 8.33, 2: 8.33, 3: 16.66, 4: 16.66,
    5: 4.17, 6: 4.17, 7: 4.17, 8: 8.33, 9: 8.33,
}


class TransientInjector:
    def __init__(self):
        self.active = False
        self.unit_id = None
        self.start_time = None
        self.duration_sec = 30.0
        self.phase = "idle"

    def trigger(self, unit_id, duration=30.0):
        self.active = True
        self.unit_id = unit_id
        self.start_time = time.time()
        self.duration_sec = duration
        self.phase = "rising"

    def get_deviation(self, point_idx, current_time):
        if not self.active:
            return 0.0

        elapsed = current_time - self.start_time

        if elapsed > self.duration_sec:
            self.active = False
            self.phase = "idle"
            return 0.0

        progress = elapsed / self.duration_sec

        if progress < 0.15:
            self.phase = "rising"
            envelope = math.sin(progress / 0.15 * math.pi / 2)
        elif progress < 0.4:
            self.phase = "peak"
            envelope = 1.0
        else:
            self.phase = "settling"
            envelope = math.exp(-3.0 * (progress - 0.4))

        if point_idx in (0, 1, 2, 3, 4):
            return 0.25 * envelope
        elif point_idx in (5, 6, 7, 8, 9):
            return -0.20 * envelope
        elif point_idx in (10, 11):
            return 0.35 * envelope
        elif point_idx in (12, 13):
            return -0.6 * envelope
        elif point_idx in (16, 17, 18, 19):
            return 0.12 * envelope * math.sin(elapsed * 2 * math.pi * 25)
        return 0.0


class ModbusSimulator:
    def __init__(self, host="0.0.0.0", port=502):
        self.host = host
        self.port = port
        self.registers = [0] * TOTAL_REGISTERS
        self.transient_injectors = {i: TransientInjector() for i in range(UNIT_COUNT)}
        self.condition_state = {i: 0 for i in range(UNIT_COUNT)}
        self.guide_vane_target = {i: 50.0 for i in range(UNIT_COUNT)}
        self.guide_vane_current = {i: 50.0 for i in range(UNIT_COUNT)}
        self.ball_valve_state = {i: 1.0 for i in range(UNIT_COUNT)}
        self.breaker_state = {i: 0.0 for i in range(UNIT_COUNT)}
        self.auxiliary_states = {i: {
            'dc_voltage': 230.0,
            'dc_capacity': 150.0,
            'governor_oil_pressure': 16.0,
            'ball_valve_power': 380.0,
            'lubrication_pressure': 0.35,
            'cooling_pressure': 0.25,
            'brake_pressure': 0.8,
        } for i in range(UNIT_COUNT)}
        self.lock = threading.Lock()
        self.running = True
        self.start_time = time.time()
        self._init_registers()

    def _init_registers(self):
        for unit in range(UNIT_COUNT):
            for pt in range(POINTS_PER_UNIT):
                idx = (unit * POINTS_PER_UNIT + pt) * REGISTERS_PER_POINT
                steady = STEADY_VALUES.get(pt, 100.0)
                self.registers[idx] = 0
                self.registers[idx + 1] = 0
                self._set_register_float(idx, steady)

    def _set_register_float(self, idx, value):
        packed = struct.pack('>f', value)
        hi, lo = struct.unpack('>HH', packed)
        self.registers[idx] = hi
        self.registers[idx + 1] = lo

    def _get_register_float(self, idx):
        hi = self.registers[idx]
        lo = self.registers[idx + 1]
        packed = struct.pack('>HH', hi, lo)
        return struct.unpack('>f', packed)[0]

    def update_values(self):
        while self.running:
            now = time.time()
            with self.lock:
                for unit in range(UNIT_COUNT):
                    injector = self.transient_injectors[unit]

                    for pt in range(POINTS_PER_UNIT):
                        idx = (unit * POINTS_PER_UNIT + pt) * REGISTERS_PER_POINT
                        steady = STEADY_VALUES.get(pt, 100.0)
                        noise_amp = NOISE_AMPLITUDE.get(pt, 0.5)

                        noise = random.gauss(0, noise_amp * 0.3)
                        pulsation = 0.0
                        if pt in PULSATION_FREQ_HZ:
                            freq = PULSATION_FREQ_HZ[pt]
                            pulsation = noise_amp * 0.5 * math.sin(
                                2 * math.pi * freq * now
                                + unit * 1.5
                                + pt * 0.3
                            )

                        transient_dev = injector.get_deviation(pt, now)

                        if pt == 12:
                            value = self.guide_vane_current.get(unit, 50.0) + noise
                        elif pt == 14:
                            value = self.ball_valve_state.get(unit, 1.0)
                        elif pt == 15:
                            value = self.ball_valve_state.get(unit, 1.0) * 100.0 + noise
                        elif pt == 70:
                            value = self.auxiliary_states[unit]['dc_voltage'] + noise
                        elif pt == 71:
                            value = self.auxiliary_states[unit]['dc_capacity'] + noise
                        elif pt == 72:
                            value = self.auxiliary_states[unit]['governor_oil_pressure'] + noise
                        elif pt == 73:
                            value = self.auxiliary_states[unit]['ball_valve_power'] + noise
                        elif pt == 74:
                            value = self.auxiliary_states[unit]['lubrication_pressure'] + noise
                        elif pt == 75:
                            value = self.auxiliary_states[unit]['cooling_pressure'] + noise
                        elif pt == 76:
                            value = self.auxiliary_states[unit]['brake_pressure'] + noise
                        elif 70 <= pt <= 83:
                            value = steady + noise
                        else:
                            value = steady + noise + pulsation + transient_dev * steady

                        self._set_register_float(idx, value)

                    if injector.active and injector.phase == "rising":
                        self.guide_vane_current[unit] = max(0, self.guide_vane_current[unit] - 0.5)
                    elif not injector.active:
                        diff = self.guide_vane_target[unit] - self.guide_vane_current[unit]
                        self.guide_vane_current[unit] += diff * 0.02

            time.sleep(SCAN_INTERVAL_MS / 1000.0)

    def handle_client(self, conn, addr):
        try:
            while self.running:
                header = self._recv_exact(conn, 7)
                if not header:
                    break

                tx_id, proto_id, length, unit_id = struct.unpack('>HHBH', header[:7])
                func_code = struct.unpack('B', self._recv_exact(conn, 1))[0]

                if func_code == 0x03:
                    start_hi, start_lo, qty_hi, qty_lo = struct.unpack(
                        '>HH', self._recv_exact(conn, 4)
                    )
                    start_addr = (start_hi << 16) | start_lo
                    quantity = (qty_hi << 16) | qty_lo

                    with self.lock:
                        byte_count = quantity * 2
                        resp_data = bytearray()
                        for reg_idx in range(quantity):
                            abs_idx = start_addr + reg_idx
                            if 0 <= abs_idx < TOTAL_REGISTERS:
                                resp_data += struct.pack('>H', self.registers[abs_idx])
                            else:
                                resp_data += struct.pack('>H', 0)

                    resp = struct.pack('>HHB', tx_id, proto_id, 3 + byte_count)
                    resp += struct.pack('BB', unit_id, func_code)
                    resp += struct.pack('B', byte_count)
                    resp += resp_data

                    conn.sendall(resp)

                elif func_code == 0x06:
                    start_hi, start_lo, val_hi, val_lo = struct.unpack(
                        '>HH', self._recv_exact(conn, 4)
                    )
                    resp = header[:7] + struct.pack('B', func_code)
                    resp += struct.pack('>HH', start_hi, start_lo)
                    resp += struct.pack('>HH', val_hi, val_lo)
                    conn.sendall(resp)

                else:
                    resp = header[:7] + struct.pack('BB', func_code | 0x80, 0x01)
                    conn.sendall(resp)

        except (ConnectionResetError, BrokenPipeError, OSError):
            pass
        finally:
            conn.close()

    def _recv_exact(self, conn, n):
        data = bytearray()
        while len(data) < n:
            chunk = conn.recv(n - len(data))
            if not chunk:
                return None
            data += chunk
        return bytes(data)

    def start(self):
        update_thread = threading.Thread(target=self.update_values, daemon=True)
        update_thread.start()

        server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        server.bind((self.host, self.port))
        server.listen(5)
        server.settimeout(1.0)

        print(f"Modbus TCP Simulator listening on {self.host}:{self.port}")
        print(f"  Units: {UNIT_COUNT}, Points/Unit: {POINTS_PER_UNIT}, Interval: {SCAN_INTERVAL_MS}ms")

        while self.running:
            try:
                conn, addr = server.accept()
                conn.settimeout(5.0)
                t = threading.Thread(target=self.handle_client, args=(conn, addr), daemon=True)
                t.start()
            except socket.timeout:
                continue
            except OSError:
                break

        server.close()

    def trigger_transient(self, unit_id, duration=30.0):
        with self.lock:
            if 0 <= unit_id < UNIT_COUNT:
                self.transient_injectors[unit_id].trigger(unit_id, duration)
                self.condition_state[unit_id] = 1
                self.guide_vane_target[unit_id] = 0.0
                self.ball_valve_state[unit_id] = 0.0
                self.breaker_state[unit_id] = 0.0
                print(f"Transient triggered on Unit {unit_id + 1} (duration={duration}s)")

    def set_condition(self, unit_id, condition):
        with self.lock:
            if 0 <= unit_id < UNIT_COUNT:
                self.condition_state[unit_id] = condition
                conditions = {0: "停机", 1: "发电", 2: "抽水", 3: "调相"}
                if condition == 0:
                    self.guide_vane_target[unit_id] = 0.0
                    self.ball_valve_state[unit_id] = 0.0
                    self.breaker_state[unit_id] = 0.0
                elif condition == 1:
                    self.guide_vane_target[unit_id] = 80.0
                    self.ball_valve_state[unit_id] = 1.0
                    self.breaker_state[unit_id] = 1.0
                elif condition == 2:
                    self.guide_vane_target[unit_id] = 70.0
                    self.ball_valve_state[unit_id] = 1.0
                    self.breaker_state[unit_id] = 1.0
                elif condition == 3:
                    self.guide_vane_target[unit_id] = 20.0
                    self.ball_valve_state[unit_id] = 1.0
                    self.breaker_state[unit_id] = 1.0
                print(f"Unit {unit_id + 1} condition set to: {conditions.get(condition, 'Unknown')}")

    def inject_fault(self, unit_id, component, fault_value=None):
        with self.lock:
            if 0 <= unit_id < UNIT_COUNT:
                component_map = {
                    'dc_voltage': ('dc_voltage', 100.0),
                    'dc_capacity': ('dc_capacity', 50.0),
                    'governor_oil': ('governor_oil_pressure', 5.0),
                    'ball_valve_power': ('ball_valve_power', 100.0),
                    'lubrication': ('lubrication_pressure', 0.1),
                    'cooling': ('cooling_pressure', 0.05),
                    'brake': ('brake_pressure', 0.2),
                }

                if component in component_map:
                    key, default_fault = component_map[component]
                    value = fault_value if fault_value is not None else default_fault
                    self.auxiliary_states[unit_id][key] = value
                    print(f"Fault injected on Unit {unit_id + 1}: {component} = {value}")
                    return {"unit_id": unit_id, "component": component, "value": value}

            return {"error": "Invalid unit or component"}

    def clear_fault(self, unit_id, component):
        with self.lock:
            if 0 <= unit_id < UNIT_COUNT:
                component_map = {
                    'dc_voltage': ('dc_voltage', 230.0),
                    'dc_capacity': ('dc_capacity', 150.0),
                    'governor_oil': ('governor_oil_pressure', 16.0),
                    'ball_valve_power': ('ball_valve_power', 380.0),
                    'lubrication': ('lubrication_pressure', 0.35),
                    'cooling': ('cooling_pressure', 0.25),
                    'brake': ('brake_pressure', 0.8),
                }

                if component in component_map:
                    key, normal_value = component_map[component]
                    self.auxiliary_states[unit_id][key] = normal_value
                    print(f"Fault cleared on Unit {unit_id + 1}: {component}")
                    return {"unit_id": unit_id, "component": component, "value": normal_value}
                elif component == 'all':
                    for key, normal_value in [('dc_voltage', 230.0), ('dc_capacity', 150.0),
                                              ('governor_oil_pressure', 16.0), ('ball_valve_power', 380.0),
                                              ('lubrication_pressure', 0.35), ('cooling_pressure', 0.25),
                                              ('brake_pressure', 0.8)]:
                        self.auxiliary_states[unit_id][key] = normal_value
                    print(f"All faults cleared on Unit {unit_id + 1}")
                    return {"unit_id": unit_id, "component": "all", "status": "cleared"}

            return {"error": "Invalid unit or component"}


def http_api(simulator):
    from http.server import HTTPServer, BaseHTTPRequestHandler
    from urllib.parse import urlparse, parse_qs

    class Handler(BaseHTTPRequestHandler):
        def do_POST(self):
            path = urlparse(self.path).path
            if path == "/api/transient":
                body = self.rfile.read(int(self.headers.get('Content-Length', 0)))
                params = json.loads(body) if body else {}
                unit_id = params.get("unit_id", 0)
                duration = params.get("duration", 30.0)
                simulator.trigger_transient(unit_id, duration)
                self._json_response({"status": "ok", "unit_id": unit_id, "duration": duration})
            elif path == "/api/condition":
                body = self.rfile.read(int(self.headers.get('Content-Length', 0)))
                params = json.loads(body) if body else {}
                unit_id = params.get("unit_id", 0)
                condition = params.get("condition", 0)
                simulator.set_condition(unit_id, condition)
                self._json_response({"status": "ok", "unit_id": unit_id, "condition": condition})
            elif path == "/api/fault-inject":
                body = self.rfile.read(int(self.headers.get('Content-Length', 0)))
                params = json.loads(body) if body else {}
                unit_id = params.get("unit_id", 0)
                component = params.get("component", "")
                fault_value = params.get("value", None)
                result = simulator.inject_fault(unit_id, component, fault_value)
                self._json_response({"status": "ok", **result})
            elif path == "/api/fault-clear":
                body = self.rfile.read(int(self.headers.get('Content-Length', 0)))
                params = json.loads(body) if body else {}
                unit_id = params.get("unit_id", 0)
                component = params.get("component", "")
                result = simulator.clear_fault(unit_id, component)
                self._json_response({"status": "ok", **result})
            else:
                self._json_response({"error": "not found"}, 404)

        def do_GET(self):
            parsed = urlparse(self.path)
            path = parsed.path
            if path == "/api/status":
                status = {
                    "units": [
                        {
                            "unit_id": i,
                            "condition": simulator.condition_state.get(i, 0),
                            "guide_vane": round(simulator.guide_vane_current.get(i, 0), 2),
                            "ball_valve": simulator.ball_valve_state.get(i, 0),
                            "in_transient": simulator.transient_injectors[i].active,
                        }
                        for i in range(UNIT_COUNT)
                    ]
                }
                self._json_response(status)
            else:
                self._json_response({"error": "not found"}, 404)

        def _json_response(self, data, code=200):
            self.send_response(code)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(json.dumps(data).encode())

        def log_message(self, format, *args):
            pass

    server = HTTPServer(("0.0.0.0", 8080), Handler)
    print("Simulator HTTP API listening on 0.0.0.0:8080")
    server.serve_forever()


def main():
    host = os.environ.get("MODBUS_HOST", "0.0.0.0")
    port = int(os.environ.get("MODBUS_PORT", 502))

    simulator = ModbusSimulator(host, port)

    api_thread = threading.Thread(target=http_api, args=(simulator,), daemon=True)
    api_thread.start()

    def signal_handler(sig, frame):
        print("\nShutting down simulator...")
        simulator.running = False
        sys.exit(0)

    signal.signal(signal.SIGINT, signal_handler)
    signal.signal(signal.SIGTERM, signal_handler)

    simulator.start()


if __name__ == "__main__":
    import os
    main()
