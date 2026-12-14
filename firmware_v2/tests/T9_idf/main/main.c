#include <inttypes.h>
#include <math.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "driver/gpio.h"
#include "driver/i2s_std.h"
#include "esp_err.h"
#include "esp_log.h"
#include "esp_system.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "freertos/stream_buffer.h"
#include "freertos/task.h"
#include "usb/usb_helpers.h"
#include "usb/usb_host.h"
#include "usb/usb_types_ch9.h"
#include "usb/usb_types_stack.h"

// Chan phan cung giong rv_pins.h (ESP32-S3 N16R8)
#define PIN_I2S0_MCLK GPIO_NUM_5
#define PIN_I2S0_BCLK GPIO_NUM_6
#define PIN_I2S0_WS   GPIO_NUM_7
#define PIN_AMP_DIN   GPIO_NUM_15
#define PIN_AMP_SD    GPIO_NUM_9
#define PIN_K35_BTN   GPIO_NUM_21
// USB OTG Host dung co dinh GPIO 19 (D-) va GPIO 20 (D+)

#define DEFAULT_FS        16000U
#define GAIN              1.0f
#define OUT_FRAMES        256
#define AUTO_PRESS_K35    0
#define K35_DELAY_MS      500
#define K35_PRESS_MS      3000

#define UAC_SUBCLASS_AUDIOSTREAMING 0x02
#define UAC_CS_INTERFACE            0x24
#define UAC_CS_ENDPOINT             0x25
#define UAC_AS_GENERAL              0x01
#define UAC_AS_FORMAT_TYPE          0x02
#define UAC_FORMAT_TYPE_I           0x01
#define UAC_FORMAT_PCM              0x0001
#define UAC_EP_GENERAL              0x01

#define NUM_ISOC_XFERS   4
#define PACKETS_PER_XFER 8
#define STREAM_BUF_BYTES 32768

static const char *TAG = "T9_IDF";

typedef struct {
    bool valid;
    uint8_t intf_num;
    uint8_t alt_setting;
    uint8_t ep_addr;
    uint16_t ep_mps;
    bool ep_has_freq_ctrl;
    uint8_t channels;
    uint8_t subframe;
    uint8_t bits;
    uint8_t sam_freq_type;
    uint32_t freq;
    int score;
} uac_in_candidate_t;

static i2s_chan_handle_t s_tx_chan = NULL;
static StreamBufferHandle_t s_mic_stream = NULL;
static usb_host_client_handle_t s_client_hdl = NULL;
static usb_device_handle_t s_dev_hdl = NULL;
static SemaphoreHandle_t s_ctrl_sem = NULL;
static SemaphoreHandle_t s_usb_ready_sem = NULL;
static usb_transfer_t *s_isoc_xfers[NUM_ISOC_XFERS] = {0};

static volatile bool s_pending_open = false;
static volatile bool s_pending_close = false;
static volatile bool s_streaming = false;
static volatile bool s_dev_gone = false;
static volatile bool s_usb_host_ok = false;
static volatile uint8_t s_pending_addr = 0;
static int s_inflight_xfers = 0;
static volatile uint32_t s_usb_drop_bytes = 0;
static volatile uint32_t s_isoc_cb_cnt = 0;
static volatile int s_last_xfer_status = -1, s_last_pkt_status = -1, s_last_pkt_bytes = -1;

static uac_in_candidate_t s_active_uac = {0};
static uint32_t s_current_i2s_fs = DEFAULT_FS;
static int32_t s_out_buf[OUT_FRAMES * 2];
static int16_t s_in_mono[OUT_FRAMES];

static uint32_t now_ms(void) { return (uint32_t)(esp_timer_get_time() / 1000ULL); }

#if AUTO_PRESS_K35
static void k35_power_task(void *arg) {
    vTaskDelay(pdMS_TO_TICKS(K35_DELAY_MS));
    gpio_set_direction(PIN_K35_BTN, GPIO_MODE_OUTPUT);
    gpio_set_level(PIN_K35_BTN, 0);
    ESP_LOGI(TAG, "[K35] nhan nut bat bo thu (3 giay)");
    vTaskDelay(pdMS_TO_TICKS(K35_PRESS_MS));
    gpio_set_direction(PIN_K35_BTN, GPIO_MODE_INPUT);
    ESP_LOGI(TAG, "[K35] tha nut");
    vTaskDelete(NULL);
}
#endif

static uint32_t read_u24(const uint8_t *p) {
    return (uint32_t)p[0] | ((uint32_t)p[1] << 8) | ((uint32_t)p[2] << 16);
}

static uint32_t pick_preferred_freq(const uint8_t *d, uint8_t len, uint8_t sam_freq_type) {
    static const uint32_t pref[] = {16000, 48000, 44100, 32000, 24000, 8000};
    if (sam_freq_type == 0) {
        if (len < 14) return 0;
        uint32_t min_f = read_u24(d + 8);
        uint32_t max_f = read_u24(d + 11);
        for (size_t i = 0; i < sizeof(pref) / sizeof(pref[0]); i++) {
            if (pref[i] >= min_f && pref[i] <= max_f) return pref[i];
        }
        return min_f;
    }
    uint32_t best = 0;
    int best_rank = 99;
    for (uint8_t k = 0; k < sam_freq_type && (8 + k * 3 + 2) < len; k++) {
        uint32_t f = read_u24(d + 8 + k * 3);
        if (!best) best = f;
        for (int r = 0; r < (int)(sizeof(pref) / sizeof(pref[0])); r++) {
            if (f == pref[r] && r < best_rank) {
                best_rank = r;
                best = f;
            }
        }
    }
    return best;
}

static int score_candidate(const uac_in_candidate_t *c) {
    int s = 0;
    if (c->bits == 16) s += 100;
    else if (c->bits == 24) s += 50;
    if (c->channels == 1) s += 30;
    if (c->freq == 16000) s += 20;
    else if (c->freq == 48000) s += 15;
    else if (c->freq == 44100) s += 10;
    return s;
}

static uac_in_candidate_t find_best_uac_mic(const usb_config_desc_t *cfg) {
    uac_in_candidate_t best = {0};
    uac_in_candidate_t cur = {0};
    bool in_audio_stream = false;
    bool is_pcm = false;
    bool has_fmt = false;
    int off = 0;
    const usb_standard_desc_t *desc = (const usb_standard_desc_t *)cfg;

    while ((desc = usb_parse_next_descriptor(desc, cfg->wTotalLength, &off)) != NULL) {
        const uint8_t *d = (const uint8_t *)desc;
        if (desc->bDescriptorType == USB_B_DESCRIPTOR_TYPE_INTERFACE && desc->bLength >= USB_INTF_DESC_SIZE) {
            if (in_audio_stream && is_pcm && has_fmt && cur.ep_addr && cur.ep_mps > 0 && cur.freq > 0) {
                cur.valid = true;
                cur.score = score_candidate(&cur);
                if (!best.valid || cur.score > best.score) best = cur;
            }
            const usb_intf_desc_t *intf = (const usb_intf_desc_t *)desc;
            memset(&cur, 0, sizeof(cur));
            is_pcm = false;
            has_fmt = false;
            in_audio_stream = (intf->bInterfaceClass == USB_CLASS_AUDIO &&
                               intf->bInterfaceSubClass == UAC_SUBCLASS_AUDIOSTREAMING &&
                               intf->bAlternateSetting > 0 && intf->bNumEndpoints > 0);
            cur.intf_num = intf->bInterfaceNumber;
            cur.alt_setting = intf->bAlternateSetting;
            continue;
        }
        if (!in_audio_stream) continue;

        if (desc->bDescriptorType == UAC_CS_INTERFACE && desc->bLength >= 3) {
            if (d[2] == UAC_AS_GENERAL && desc->bLength >= 7) {
                uint16_t fmt_tag = (uint16_t)d[5] | ((uint16_t)d[6] << 8);
                is_pcm = (fmt_tag == UAC_FORMAT_PCM);
            } else if (d[2] == UAC_AS_FORMAT_TYPE && desc->bLength >= 11 && d[3] == UAC_FORMAT_TYPE_I) {
                uint8_t ch = d[4], sub = d[5], bits = d[6], sft = d[7];
                uint32_t f = pick_preferred_freq(d, desc->bLength, sft);
                if ((ch == 1 || ch == 2) && (bits == 16 || bits == 24 || bits == 32) &&
                    sub >= (bits + 7) / 8 && f > 0) {
                    cur.channels = ch;
                    cur.subframe = sub;
                    cur.bits = bits;
                    cur.sam_freq_type = sft;
                    cur.freq = f;
                    has_fmt = true;
                }
            }
        } else if (desc->bDescriptorType == USB_B_DESCRIPTOR_TYPE_ENDPOINT && desc->bLength >= USB_EP_DESC_SIZE) {
            const usb_ep_desc_t *ep = (const usb_ep_desc_t *)desc;
            if (USB_EP_DESC_GET_EP_DIR(ep) == 1 && USB_EP_DESC_GET_XFERTYPE(ep) == USB_TRANSFER_TYPE_ISOCHRONOUS) {
                uint16_t mps = USB_EP_DESC_GET_MPS(ep);
                if (mps > 0 && mps <= 1023) {
                    cur.ep_addr = ep->bEndpointAddress;
                    cur.ep_mps = mps;
                }
            }
        } else if (desc->bDescriptorType == UAC_CS_ENDPOINT && desc->bLength >= 4 && d[2] == UAC_EP_GENERAL) {
            cur.ep_has_freq_ctrl = (d[3] & 0x01) != 0;
        }
    }

    if (in_audio_stream && is_pcm && has_fmt && cur.ep_addr && cur.ep_mps > 0 && cur.freq > 0) {
        cur.valid = true;
        cur.score = score_candidate(&cur);
        if (!best.valid || cur.score > best.score) best = cur;
    }
    return best;
}

static void print_class_desc(const usb_standard_desc_t *d) {
    const uint8_t *b = (const uint8_t *)d;
    printf("  CS_DESC (len=%u type=0x%02X):", b[0], b[1]);
    for (int i = 0; i < b[0]; i++) printf(" %02X", b[i]);
    printf("\n");
}

static void ctrl_xfer_cb(usb_transfer_t *xfer) {
    if (xfer->context) xSemaphoreGive((SemaphoreHandle_t)xfer->context);
}

static esp_err_t uac_ctrl_xfer(uint8_t bm_req, uint8_t b_req, uint16_t w_val, uint16_t w_idx, uint8_t *buf, uint16_t len) {
    usb_transfer_t *xfer = NULL;
    esp_err_t err = usb_host_transfer_alloc(8 + len, 0, &xfer);
    if (err != ESP_OK) return err;

    while (xSemaphoreTake(s_ctrl_sem, 0) == pdTRUE) {}
    xfer->data_buffer[0] = bm_req;
    xfer->data_buffer[1] = b_req;
    xfer->data_buffer[2] = w_val & 0xFF;
    xfer->data_buffer[3] = (w_val >> 8) & 0xFF;
    xfer->data_buffer[4] = w_idx & 0xFF;
    xfer->data_buffer[5] = (w_idx >> 8) & 0xFF;
    xfer->data_buffer[6] = len & 0xFF;
    xfer->data_buffer[7] = (len >> 8) & 0xFF;
    if ((bm_req & 0x80) == 0 && len > 0 && buf) memcpy(xfer->data_buffer + 8, buf, len);
    xfer->num_bytes = 8 + len;
    xfer->device_handle = s_dev_hdl;
    xfer->callback = ctrl_xfer_cb;
    xfer->context = s_ctrl_sem;

    err = usb_host_transfer_submit_control(s_client_hdl, xfer);
    if (err == ESP_OK) {
        uint32_t t0 = now_ms();
        bool done = false;
        while (now_ms() - t0 < 500) {
            usb_host_client_handle_events(s_client_hdl, pdMS_TO_TICKS(10));
            if (xSemaphoreTake(s_ctrl_sem, 0) == pdTRUE) {
                done = true;
                break;
            }
        }
        if (!done) err = ESP_ERR_TIMEOUT;
        else if (xfer->status != USB_TRANSFER_STATUS_COMPLETED) err = ESP_FAIL;
        else if ((bm_req & 0x80) != 0 && len > 0 && buf) memcpy(buf, xfer->data_buffer + 8, len);
    }
    usb_host_transfer_free(xfer);
    return err;
}

static esp_err_t uac_set_sample_rate(uint8_t ep_addr, uint32_t freq) {
    uint8_t buf[3] = {freq & 0xFF, (freq >> 8) & 0xFF, (freq >> 16) & 0xFF};
    return uac_ctrl_xfer(USB_BM_REQUEST_TYPE_DIR_OUT | USB_BM_REQUEST_TYPE_TYPE_CLASS | USB_BM_REQUEST_TYPE_RECIP_ENDPOINT,
                         0x01, 0x0100, ep_addr, buf, 3);
}

static void uac_unmute_mic_fu(const usb_config_desc_t *cfg) {
    int off = 0;
    const usb_standard_desc_t *desc = (const usb_standard_desc_t *)cfg;
    uint8_t ac_intf = 0, fu_id = 0;
    bool in_ac = false;
    while ((desc = usb_parse_next_descriptor(desc, cfg->wTotalLength, &off)) != NULL) {
        const uint8_t *d = (const uint8_t *)desc;
        if (desc->bDescriptorType == USB_B_DESCRIPTOR_TYPE_INTERFACE && desc->bLength >= USB_INTF_DESC_SIZE) {
            const usb_intf_desc_t *intf = (const usb_intf_desc_t *)desc;
            in_ac = (intf->bInterfaceClass == USB_CLASS_AUDIO && intf->bInterfaceSubClass == 0x01);
            if (in_ac) ac_intf = intf->bInterfaceNumber;
        } else if (in_ac && desc->bDescriptorType == UAC_CS_INTERFACE && desc->bLength >= 7 && d[2] == 0x06) {
            fu_id = d[3];
            break;
        }
    }
    if (!fu_id) return;
    uint16_t w_idx = ((uint16_t)fu_id << 8) | ac_intf;
    uint8_t mute = 0;
    if (uac_ctrl_xfer(0xA1, 0x81, 0x0100, w_idx, &mute, 1) == ESP_OK) {
        printf("[USB] FU%u MUTE ban dau = %u\n", fu_id, mute);
    }
    mute = 0;
    esp_err_t e1 = uac_ctrl_xfer(0x21, 0x01, 0x0100, w_idx, &mute, 1);
    esp_err_t e2 = uac_ctrl_xfer(0x21, 0x01, 0x0101, w_idx, &mute, 1);
    uint8_t vol_cur[2] = {0}, vol_max[2] = {0};
    if (uac_ctrl_xfer(0xA1, 0x81, 0x0201, w_idx, vol_cur, 2) == ESP_OK &&
        uac_ctrl_xfer(0xA1, 0x83, 0x0201, w_idx, vol_max, 2) == ESP_OK) {
        int16_t vc = (int16_t)(vol_cur[0] | (vol_cur[1] << 8));
        int16_t vm = (int16_t)(vol_max[0] | (vol_max[1] << 8));
        printf("[USB] FU%u VOL cur=%d max=%d -> unmute=%s/%s\n", fu_id, vc, vm,
               esp_err_to_name(e1), esp_err_to_name(e2));
        uac_ctrl_xfer(0x21, 0x01, 0x0201, w_idx, vol_max, 2);
    } else {
        printf("[USB] FU%u unmute=%s/%s\n", fu_id, esp_err_to_name(e1), esp_err_to_name(e2));
    }
}

static int16_t read_sample_16(const uint8_t *p, uint8_t subframe, uint8_t bits) {
    if (bits == 16 || subframe == 2) return (int16_t)((uint16_t)p[0] | ((uint16_t)p[1] << 8));
    if (subframe == 3) return (int16_t)((uint16_t)p[1] | ((uint16_t)p[2] << 8));
    return (int16_t)((uint16_t)p[2] | ((uint16_t)p[3] << 8));
}

static void push_pcm_packet(const uint8_t *data, int bytes) {
    static int16_t tmp[512];
    int stride = s_active_uac.channels * s_active_uac.subframe;
    if (stride <= 0) return;
    int frames = bytes / stride;
    int off = 0;
    while (off < frames) {
        int n = frames - off;
        if (n > (int)(sizeof(tmp) / sizeof(tmp[0]))) n = (int)(sizeof(tmp) / sizeof(tmp[0]));
        for (int i = 0; i < n; i++) {
            const uint8_t *f = data + (off + i) * stride;
            if (s_active_uac.channels == 1) {
                tmp[i] = read_sample_16(f, s_active_uac.subframe, s_active_uac.bits);
            } else {
                int32_t l = read_sample_16(f, s_active_uac.subframe, s_active_uac.bits);
                int32_t r = read_sample_16(f + s_active_uac.subframe, s_active_uac.subframe, s_active_uac.bits);
                tmp[i] = (int16_t)((l + r) / 2);
            }
        }
        size_t want = (size_t)n * sizeof(int16_t);
        size_t put = xStreamBufferSend(s_mic_stream, tmp, want, 0);
        if (put < want) s_usb_drop_bytes += (uint32_t)(want - put);
        off += n;
    }
}

static void isoc_xfer_cb(usb_transfer_t *xfer) {
    s_isoc_cb_cnt++;
    s_last_xfer_status = (int)xfer->status;
    if (xfer->num_isoc_packets > 0) {
        s_last_pkt_status = (int)xfer->isoc_packet_desc[0].status;
        s_last_pkt_bytes = xfer->isoc_packet_desc[0].actual_num_bytes;
    }
    if (!s_streaming || s_dev_gone || xfer->status == USB_TRANSFER_STATUS_NO_DEVICE) {
        s_inflight_xfers--;
        return;
    }
    uint16_t pkt_stride = s_active_uac.ep_mps;
    for (int p = 0; p < xfer->num_isoc_packets; p++) {
        const usb_isoc_packet_desc_t *desc = &xfer->isoc_packet_desc[p];
        if (desc->status == USB_TRANSFER_STATUS_COMPLETED && desc->actual_num_bytes > 0) {
            push_pcm_packet(xfer->data_buffer + (size_t)p * pkt_stride, desc->actual_num_bytes);
        }
    }
    if (!s_streaming || s_dev_gone || usb_host_transfer_submit(xfer) != ESP_OK) {
        s_inflight_xfers--;
    }
}

static void close_uac_device(void) {
    s_streaming = false;
    if (s_dev_hdl && s_active_uac.valid) {
        usb_host_endpoint_halt(s_dev_hdl, s_active_uac.ep_addr);
        usb_host_endpoint_flush(s_dev_hdl, s_active_uac.ep_addr);
        uint32_t t0 = now_ms();
        while (s_inflight_xfers > 0 && now_ms() - t0 < 500) {
            usb_host_client_handle_events(s_client_hdl, pdMS_TO_TICKS(10));
        }
    }
    for (int i = 0; i < NUM_ISOC_XFERS; i++) {
        if (s_isoc_xfers[i]) {
            usb_host_transfer_free(s_isoc_xfers[i]);
            s_isoc_xfers[i] = NULL;
        }
    }
    if (s_dev_hdl) {
        if (s_active_uac.valid) usb_host_interface_release(s_client_hdl, s_dev_hdl, s_active_uac.intf_num);
        usb_host_device_close(s_client_hdl, s_dev_hdl);
        s_dev_hdl = NULL;
    }
    memset(&s_active_uac, 0, sizeof(s_active_uac));
    s_inflight_xfers = 0;
    s_dev_gone = false;
    gpio_set_level(PIN_AMP_SD, 0);
    printf("[USB] da ngat mic, tat tam loa\n");
}

static void open_uac_device(uint8_t addr) {
    if (s_dev_hdl) close_uac_device();
    esp_err_t err = usb_host_device_open(s_client_hdl, addr, &s_dev_hdl);
    if (err != ESP_OK) {
        printf("[USB] LOI mo thiet bi addr=%u (%s)\n", addr, esp_err_to_name(err));
        return;
    }
    const usb_device_desc_t *dev_desc = NULL;
    if (usb_host_get_device_descriptor(s_dev_hdl, &dev_desc) == ESP_OK && dev_desc) {
        printf("[USB] phat hien thiet bi VID=%04X PID=%04X\n", dev_desc->idVendor, dev_desc->idProduct);
    }
    const usb_config_desc_t *cfg = NULL;
    if (usb_host_get_active_config_descriptor(s_dev_hdl, &cfg) != ESP_OK || !cfg) {
        printf("[USB] LOI doc config descriptor\n");
        close_uac_device();
        return;
    }
    usb_print_config_descriptor(cfg, print_class_desc);
    s_active_uac = find_best_uac_mic(cfg);
    if (!s_active_uac.valid) {
        printf("[USB] LOI: thiet bi khong co giao dien UAC 1.0 AudioStreaming IN (PCM)\n");
        close_uac_device();
        return;
    }
    printf("[USB] chon UAC intf=%u alt=%u ep=0x%02X mps=%u | %" PRIu32 " Hz, %u-bit, %u kenh\n",
           s_active_uac.intf_num, s_active_uac.alt_setting, s_active_uac.ep_addr, s_active_uac.ep_mps,
           s_active_uac.freq, s_active_uac.bits, s_active_uac.channels);

    err = usb_host_interface_claim(s_client_hdl, s_dev_hdl, s_active_uac.intf_num, s_active_uac.alt_setting);
    if (err != ESP_OK) {
        printf("[USB] LOI claim interface (%s)\n", esp_err_to_name(err));
        s_active_uac.valid = false;
        close_uac_device();
        return;
    }
    err = uac_ctrl_xfer(USB_BM_REQUEST_TYPE_DIR_OUT | USB_BM_REQUEST_TYPE_TYPE_STANDARD | USB_BM_REQUEST_TYPE_RECIP_INTERFACE,
                        USB_B_REQUEST_SET_INTERFACE, s_active_uac.alt_setting, s_active_uac.intf_num, NULL, 0);
    printf("[USB] SET_INTERFACE(%u, %u) -> %s\n", s_active_uac.intf_num, s_active_uac.alt_setting, esp_err_to_name(err));
    uac_unmute_mic_fu(cfg);
    if (s_active_uac.ep_has_freq_ctrl || s_active_uac.sam_freq_type != 1) {
        esp_err_t ferr = uac_set_sample_rate(s_active_uac.ep_addr, s_active_uac.freq);
        if (ferr != ESP_OK) {
            printf("[USB] canh bao SET_CUR %" PRIu32 " Hz -> %s\n", s_active_uac.freq, esp_err_to_name(ferr));
        }
    }

    xStreamBufferReset(s_mic_stream);
    s_usb_drop_bytes = 0;
    s_dev_gone = false;
    s_streaming = true;
    s_inflight_xfers = 0;

    for (int i = 0; i < NUM_ISOC_XFERS; i++) {
        err = usb_host_transfer_alloc(PACKETS_PER_XFER * s_active_uac.ep_mps, PACKETS_PER_XFER, &s_isoc_xfers[i]);
        if (err != ESP_OK) {
            printf("[USB] LOI cap phat ISOC transfer (%s)\n", esp_err_to_name(err));
            close_uac_device();
            return;
        }
        usb_transfer_t *x = s_isoc_xfers[i];
        x->device_handle = s_dev_hdl;
        x->bEndpointAddress = s_active_uac.ep_addr;
        x->callback = isoc_xfer_cb;
        x->num_bytes = PACKETS_PER_XFER * s_active_uac.ep_mps;
        for (int p = 0; p < PACKETS_PER_XFER; p++) x->isoc_packet_desc[p].num_bytes = s_active_uac.ep_mps;
    }
    for (int i = 0; i < NUM_ISOC_XFERS; i++) {
        s_inflight_xfers++;
        err = usb_host_transfer_submit(s_isoc_xfers[i]);
        if (err != ESP_OK) {
            s_inflight_xfers--;
            printf("[USB] LOI submit ISOC (%s)\n", esp_err_to_name(err));
            close_uac_device();
            return;
        }
    }
    gpio_set_level(PIN_AMP_SD, 1);
    printf("[USB] dang thu mic UAC -> loa I2S0\n");
}

static void client_event_cb(const usb_host_client_event_msg_t *msg, void *arg) {
    if (msg->event == USB_HOST_CLIENT_EVENT_NEW_DEV) {
        s_pending_addr = msg->new_dev.address;
        s_pending_open = true;
    } else if (msg->event == USB_HOST_CLIENT_EVENT_DEV_GONE) {
        s_dev_gone = true;
        s_pending_close = true;
    }
}

static void usb_lib_task(void *arg) {
    usb_host_config_t host_cfg = {
        .skip_phy_setup = false,
        .root_port_unpowered = false,
        .intr_flags = ESP_INTR_FLAG_LOWMED,
        .peripheral_map = BIT0,
    };
    esp_err_t err = usb_host_install(&host_cfg);
    s_usb_host_ok = (err == ESP_OK);
    xSemaphoreGive(s_usb_ready_sem);
    if (!s_usb_host_ok) {
        printf("T9 LOI: usb_host_install -> %s\n", esp_err_to_name(err));
        vTaskDelete(NULL);
        return;
    }
    for (;;) {
        uint32_t flags = 0;
        usb_host_lib_handle_events(portMAX_DELAY, &flags);
    }
}

static void usb_client_task(void *arg) {
    usb_host_client_config_t cfg = {
        .is_synchronous = false,
        .max_num_event_msg = 5,
        .async = {
            .client_event_callback = client_event_cb,
            .callback_arg = NULL,
        },
    };
    ESP_ERROR_CHECK(usb_host_client_register(&cfg, &s_client_hdl));
    for (;;) {
        usb_host_client_handle_events(s_client_hdl, pdMS_TO_TICKS(20));
        if (s_pending_close) {
            s_pending_close = false;
            printf("[USB] su kien DEV_GONE\n");
            close_uac_device();
        }
        if (s_pending_open) {
            s_pending_open = false;
            uint8_t addr = s_pending_addr;
            printf("[USB] su kien NEW_DEV addr=%u\n", addr);
            open_uac_device(addr);
        }
    }
}

static float dbfs(int32_t peak) { return peak ? 20.0f * log10f((float)peak / 32768.0f) : -180.0f; }

static bool init_i2s_tx(void) {
    i2s_chan_config_t chan_cfg = I2S_CHANNEL_DEFAULT_CONFIG(I2S_NUM_0, I2S_ROLE_MASTER);
    if (i2s_new_channel(&chan_cfg, &s_tx_chan, NULL) != ESP_OK) return false;
    i2s_std_config_t std_cfg = {
        .clk_cfg = I2S_STD_CLK_DEFAULT_CONFIG(DEFAULT_FS),
        .slot_cfg = I2S_STD_PHILIPS_SLOT_DEFAULT_CONFIG(I2S_DATA_BIT_WIDTH_32BIT, I2S_SLOT_MODE_STEREO),
        .gpio_cfg = {
            .mclk = PIN_I2S0_MCLK,
            .bclk = PIN_I2S0_BCLK,
            .ws = PIN_I2S0_WS,
            .dout = PIN_AMP_DIN,
            .din = I2S_GPIO_UNUSED,
            .invert_flags = {false, false, false},
        },
    };
    if (i2s_channel_init_std_mode(s_tx_chan, &std_cfg) != ESP_OK) return false;
    return i2s_channel_enable(s_tx_chan) == ESP_OK;
}

static bool set_i2s_rate(uint32_t rate) {
    if (i2s_channel_disable(s_tx_chan) != ESP_OK) return false;
    i2s_std_clk_config_t clk_cfg = I2S_STD_CLK_DEFAULT_CONFIG(rate);
    esp_err_t err = i2s_channel_reconfig_std_clock(s_tx_chan, &clk_cfg);
    i2s_channel_enable(s_tx_chan);
    return err == ESP_OK;
}

void app_main(void) {
    gpio_reset_pin(PIN_K35_BTN);
    gpio_set_direction(PIN_K35_BTN, GPIO_MODE_INPUT);

    gpio_reset_pin(PIN_AMP_SD);
    gpio_set_direction(PIN_AMP_SD, GPIO_MODE_OUTPUT);
    gpio_set_level(PIN_AMP_SD, 0);

    if (!init_i2s_tx()) {
        printf("T9 LOI: khong khoi dong duoc I2S0 TX\n");
        for (;;) vTaskDelay(pdMS_TO_TICKS(1000));
    }

    s_mic_stream = xStreamBufferCreate(STREAM_BUF_BYTES, 1);
    s_ctrl_sem = xSemaphoreCreateBinary();
    s_usb_ready_sem = xSemaphoreCreateBinary();
    if (!s_mic_stream || !s_ctrl_sem || !s_usb_ready_sem) {
        printf("T9 LOI: khong cap duoc bo nho FreeRTOS\n");
        for (;;) vTaskDelay(pdMS_TO_TICKS(1000));
    }

    xTaskCreatePinnedToCore(usb_lib_task, "usb_lib", 4096, NULL, 6, NULL, 0);
    if (xSemaphoreTake(s_usb_ready_sem, pdMS_TO_TICKS(2000)) != pdTRUE || !s_usb_host_ok) {
        printf("T9 LOI: khong khoi dong duoc USB Host (GPIO 19/20)\n");
        for (;;) vTaskDelay(pdMS_TO_TICKS(1000));
    }
    xTaskCreatePinnedToCore(usb_client_task, "usb_cli", 4096, NULL, 5, NULL, 0);

#if AUTO_PRESS_K35
    if (esp_reset_reason() == ESP_RST_POWERON) xTaskCreate(k35_power_task, "k35", 2048, NULL, 1, NULL);
#endif

    printf("T9 IDF6: USB Host san sang (GPIO 19 D-, GPIO 20 D+) -> loa I2S0, he so %.1f\n", GAIN);

    int32_t peak = 0;
    uint32_t zero_cnt = 0, total = 0, clips = 0, last_print_ms = now_ms();

    for (;;) {
        if (s_streaming && s_active_uac.freq && s_active_uac.freq != s_current_i2s_fs) {
            if (set_i2s_rate(s_active_uac.freq)) {
                s_current_i2s_fs = s_active_uac.freq;
                printf("[I2S0] dong bo tan so loa -> %" PRIu32 " Hz\n", s_current_i2s_fs);
            } else {
                printf("[I2S0] LOI doi tan so -> %" PRIu32 " Hz\n", s_active_uac.freq);
            }
        }

        size_t got = xStreamBufferReceive(s_mic_stream, s_in_mono, sizeof(s_in_mono), pdMS_TO_TICKS(20));
        int frames = (int)(got / sizeof(int16_t));
        if (frames > 0) {
            for (int i = 0; i < frames; i++) {
                int32_t raw = s_in_mono[i];
                if (abs(raw) > peak) peak = abs(raw);
                if (raw == 0) zero_cnt++;
                float v = (float)raw * GAIN;
                if (v > 32767.0f) {
                    v = 32767.0f;
                    clips++;
                } else if (v < -32768.0f) {
                    v = -32768.0f;
                    clips++;
                }
                int32_t s = ((int32_t)v) << 16;
                s_out_buf[i * 2] = s;
                s_out_buf[i * 2 + 1] = s;
            }
            total += (uint32_t)frames;
            size_t written = 0;
            i2s_channel_write(s_tx_chan, s_out_buf, (size_t)frames * 2 * sizeof(int32_t), &written, portMAX_DELAY);
        }

        uint32_t now = now_ms();
        if (now - last_print_ms >= 1000) {
            last_print_ms = now;
            if (!s_streaming) {
                printf("T9 IDF6: dang cho mic USB K35 ket noi...\n");
            } else if (total > 0) {
                printf("T9 [%" PRIu32 "Hz %ub %uch]: dinh %.1f dBFS (%u%% so 0) | tran %u | rot %" PRIu32 " B\n",
                       s_active_uac.freq, s_active_uac.bits, s_active_uac.channels, dbfs(peak),
                       (unsigned)(zero_cnt * 100U / total), (unsigned)clips, s_usb_drop_bytes);
            } else {
                printf("T9: chua co PCM | isoc_cb=%" PRIu32 " xfer_st=%d pkt0_st=%d pkt0_B=%d\n",
                       s_isoc_cb_cnt, s_last_xfer_status, s_last_pkt_status, s_last_pkt_bytes);
            }
            peak = 0;
            zero_cnt = total = clips = 0;
        }
    }
}
