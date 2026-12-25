# syntax=docker/dockerfile:1.25@sha256:0adf442eae370b6087e08edc7c50b552d80ddf261576f4ebd6421006b2461f12
# The simulated customers. The build context is apps/, as for the other images.
FROM grafana/k6:2.4.0@sha256:d41bb79cd8de5a7ad619b53570e3712633e8bff0937010a5c6c57a4747e7a276
COPY loadgen/*.js /loadgen/
USER 1654:1654
# Nothing about a run goes to the makers of k6.
ENV K6_NO_USAGE_REPORT=true
ENTRYPOINT ["k6", "run", "--quiet", "/loadgen/main.js"]
