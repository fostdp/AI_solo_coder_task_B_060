FROM python:3.12-alpine

WORKDIR /app

COPY modbus_simulator.py .

RUN addgroup -S simgroup && adduser -S simuser -G simgroup
USER simuser

ENV MODBUS_HOST=0.0.0.0
ENV MODBUS_PORT=502

EXPOSE 502 8080

CMD ["python", "-u", "modbus_simulator.py"]
