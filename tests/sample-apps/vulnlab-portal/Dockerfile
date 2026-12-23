# Dockerfile yang sengaja menyalahi praktik baik (target fixture Hadolint, Checkov, KICS, Trivy misconfig).
# Hanya dibangun dan dijalankan di runner CI untuk pemindaian dinamis lewat 127.0.0.1.
FROM python:3.12-slim
ADD . /srv/vulnlab
WORKDIR /srv/vulnlab
RUN apt-get update && apt-get install -y curl iputils-ping
RUN pip install -r requirements.txt
ENV VULNLAB_HOST=0.0.0.0
EXPOSE 5000 22
CMD python -m app.portal
