// SPDX-License-Identifier: MIT
// MOCASSIN extension ABI v1. Canonical C header; it must match the Rust `#[repr(C)]` types and constants.

#ifndef MOCASSIN_EXTENSION_H
#define MOCASSIN_EXTENSION_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define MOCASSIN_EXTENSION_ABI_VERSION 1u

#define MOCASSIN_EXTENSION_OK 0
#define MOCASSIN_EXTENSION_ERR_INVALID_ARGUMENT 1
#define MOCASSIN_EXTENSION_ERR_UNAVAILABLE 2

#define MOCASSIN_LOG_ERROR 0
#define MOCASSIN_LOG_WARN  1
#define MOCASSIN_LOG_INFO  2
#define MOCASSIN_LOG_DEBUG 3
#define MOCASSIN_LOG_TRACE 4

#define MOCASSIN_PHASE_PRERUN 0u
#define MOCASSIN_PHASE_MAIN   1u
#define MOCASSIN_PHASE_MMC    2u

#define MOCASSIN_KIND_KMC 0u
#define MOCASSIN_KIND_MMC 1u

#define MOCASSIN_CYCLE_OUTCOME_UNKNOWN        0u
#define MOCASSIN_CYCLE_OUTCOME_ACCEPTED       1u
#define MOCASSIN_CYCLE_OUTCOME_REJECTED       2u
#define MOCASSIN_CYCLE_OUTCOME_SKIPPED        3u
#define MOCASSIN_CYCLE_OUTCOME_SITE_BLOCKED   4u
#define MOCASSIN_CYCLE_OUTCOME_START_UNSTABLE 5u
#define MOCASSIN_CYCLE_OUTCOME_END_UNSTABLE   6u

/*
 * Config lifetime: initialize receives config/config_len borrowed for that call only. The host config
 * callback returns bytes borrowed for the current hook/call only. Neither pointer may be retained.
 */

typedef struct MocassinExtensionHostV1 MocassinExtensionHostV1;

typedef struct MocassinSimulationStateV1 {
    uint32_t size;
    uint32_t phase;
    uint64_t cycles;
    uint64_t mcs;
    uint64_t goal;
    double simulated_time_s;
    double lattice_energy_ev;
} MocassinSimulationStateV1;

#define MOCASSIN_SIMULATION_STATE_V1_MIN_SIZE \
    (offsetof(MocassinSimulationStateV1, lattice_energy_ev) + sizeof(double))

typedef struct MocassinCycleFactsV1 {
    uint32_t size;
    uint32_t kind;
    uint32_t outcome;
    uint32_t has_delta_energy;
    uint64_t cycles;
    uint64_t mcs;
    double delta_energy_ev;
    double lattice_energy_ev;
} MocassinCycleFactsV1;

#define MOCASSIN_CYCLE_FACTS_V1_MIN_SIZE \
    (offsetof(MocassinCycleFactsV1, lattice_energy_ev) + sizeof(double))

typedef struct MocassinJobInfoV1 {
    uint32_t size;
    uint32_t kind;
    uint32_t job_id;
    uint32_t reserved;
    uint64_t target_mcsp;
    double temperature_k;
    double break_tolerance;
    const char* model_signature;
    const char* seed_hash;
    const char* shard_dir;
    const char* job_prefix;
} MocassinJobInfoV1;

#define MOCASSIN_JOB_INFO_V1_MIN_SIZE \
    (offsetof(MocassinJobInfoV1, job_prefix) + sizeof(const char*))

typedef struct MocassinExtensionV1 {
    uint32_t abi_version;
    const char* name;
    const char* version;
    /* config/config_len are borrowed for this initialize call only */
    int32_t (*initialize)(MocassinExtensionHostV1* host, const uint8_t* config, size_t config_len);
    int32_t (*before_cycle)(MocassinExtensionHostV1* host);
    int32_t (*after_cycle)(MocassinExtensionHostV1* host, const MocassinCycleFactsV1* facts);
    int32_t (*before_block)(MocassinExtensionHostV1* host);
    int32_t (*after_block)(MocassinExtensionHostV1* host);
    int32_t (*finalize)(MocassinExtensionHostV1* host);
} MocassinExtensionV1;

typedef struct MocassinExtensionHostV1 {
    uint32_t size;
    uint32_t abi_version;
    void* user_data;
    void (*log)(void* user_data, int32_t level, const char* message);
    /* returns effective config bytes borrowed for the current hook/call only */
    int32_t (*config)(void* user_data, const uint8_t** out_data, size_t* out_len);
    uint32_t (*environment_count)(void* user_data);
    uint32_t (*particle_count)(void* user_data);
    int32_t (*lattice_dimensions)(void* user_data, uint32_t* out_dimensions);
    int32_t (*particle_at)(void* user_data, uint32_t environment, uint8_t* out_particle);
    int32_t (*read_state)(void* user_data, MocassinSimulationStateV1* out_state);
    int32_t (*read_job)(void* user_data, MocassinJobInfoV1* out_job);
    int32_t (*read_cycle_facts)(void* user_data, MocassinCycleFactsV1* out_facts);
    int32_t (*request_state_save)(void* user_data);
    int32_t (*set_acceptance_scale)(void* user_data, double scale);
    int32_t (*owns_completion)(void* user_data, uint8_t enabled);
    int32_t (*request_completion)(void* user_data);
} MocassinExtensionHostV1;

#define MOCASSIN_HOST_V1_HAS_FIELD(host, field) \
    ((host) != NULL && (host)->size >= offsetof(MocassinExtensionHostV1, field) + sizeof((host)->field))

#if defined(_WIN32)
#define MOCASSIN_EXPORT __declspec(dllexport)
#else
#define MOCASSIN_EXPORT __attribute__((visibility("default")))
#endif

MOCASSIN_EXPORT const MocassinExtensionV1* mocassin_extension_entry(void);

#ifdef __cplusplus
}
#endif

#endif /* MOCASSIN_EXTENSION_H */
