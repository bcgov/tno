#!/bin/bash
# Sourced by dependencies/kafka/scripts/migration.sh; see dependencies/kafka/scripts/kafka.sh for the functions.
# Live Events audio: one message per stored audio segment plus start/stop messages, keyed by live source.
# Audio is perishable, so messages are kept for one hour; the segments themselves are in the live media store.

ensure_topic live-audio --config retention.ms=3600000
