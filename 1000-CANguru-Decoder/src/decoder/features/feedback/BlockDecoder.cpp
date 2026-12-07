#include "protocol_constants_core.h"
#if DECODER_TYPE == DEVTYPE_BLOCK

#include <Arduino.h>
#include <Ticker.h>
#include "BlockDecoder.h"
#include "CANguruPreferences.h"
#include "Core_EspNow.h"
#include "Core_Alive.h"
#include "Core_globals.h"

// ---------------------------------------------------------------------------
// Inputs: one per contact, LOW = current flows in the section (occupied)
// ---------------------------------------------------------------------------
static const uint8_t contactPins[BlockDecoder::CONTACTS] = {GPIO_NUM_4, GPIO_NUM_3};

// The track signal changes its polarity all the time; the optocoupler conducts in one
// half wave only. The 100 nF at the output smooths most of it, the rest is done here:
// sample every millisecond, count the LOW samples, evaluate every 50 ms.
static const uint32_t SAMPLE_WINDOW_MS = 50;
static const uint16_t MIN_LOW_SAMPLES = 3; // of about 50 samples
static volatile uint16_t lowSamples[BlockDecoder::CONTACTS] = {0, 0};
static Ticker sampler;

static void IRAM_ATTR sampleInputs()
{
    for (uint8_t c = 0; c < BlockDecoder::CONTACTS; c++)
        if (digitalRead(contactPins[c]) == LOW)
            lowSamples[c]++;
}

// ---------------------------------------------------------------------------
// Self-description
// ---------------------------------------------------------------------------
static const uint8_t P_ADDRESS_BRAKE = 0;
static const uint8_t P_ADDRESS_TARGET = 1;
static const uint8_t P_HOLD = 2;

static const Cg2ParamDef blockParams[] = {
    {CG2_TYPE_U8, 1, 255, 1, 1, "", "Bremskontakt: Meldeadresse", nullptr, 0, "K1", CG2_PF_KEEP_ON_RESET},
    {CG2_TYPE_U8, 1, 255, 2, 1, "", "Zielkontakt: Meldeadresse", nullptr, 0, "K2", CG2_PF_KEEP_ON_RESET},
    // a contact is reported free only after it has been free this long (dirty wheels,
    // pick-up shoe over a gap); occupied is reported at once
    {CG2_TYPE_U16, 0, 5000, 500, 100, "ms", "Nachlaufzeit", nullptr, 0, "hold", 0},
};
static const uint8_t PARAM_COUNT = sizeof(blockParams) / sizeof(blockParams[0]);

// occupied contacts as a bit mask (contact 1 = bit 0), shown as dots in the GUI
static const char *const CONTACT_NAMES[BlockDecoder::CONTACTS] = {"Bremskontakt", "Zielkontakt"};
static const Cg2InfoDef blockValues[] = {
    {"Belegt", "", CG2_TYPE_BITS, CONTACT_NAMES, BlockDecoder::CONTACTS},
};

uint8_t BlockDecoder::paramCount() const { return PARAM_COUNT; }
const Cg2ParamDef *BlockDecoder::paramDef(uint8_t n) const { return n < PARAM_COUNT ? &blockParams[n] : nullptr; }
CANguruPreferences *BlockDecoder::paramPrefs() { return &prefsBlock; }
uint8_t BlockDecoder::valueCount() const { return 1; }
const Cg2InfoDef *BlockDecoder::valueDef(uint8_t n) const { return n == 0 ? &blockValues[0] : nullptr; }

// name for Win-Digipet (configuration data)
static const char *block_getLine0() { return "CANguru-"; }
static const char *block_getLine1() { return "Block "; }

// ---------------------------------------------------------------------------
// Setup / loop
// ---------------------------------------------------------------------------
void BlockDecoder::setup()
{
    DecoderBase::setup();
    static ConfigProvider_t provider = {.getLine0 = block_getLine0, .getLine1 = block_getLine1};
    registerConfigProvider(&provider);
    DEVTYPE = DEVTYPE_BLOCK;
    VERS_HIGH = FW_BLOCK_MAJOR; // version: 0300-Constants/constants_manager.py (FW_*)
    VERS_LOW = FW_BLOCK_MINOR;

    prefsBlock.init();
    paramsLoad();

    // the board pulls up with 10 kOhm; the internal pull-up keeps an input without a
    // board at "free" instead of floating
    for (uint8_t c = 0; c < CONTACTS; c++)
        pinMode(contactPins[c], INPUT_PULLUP);

    lastEvaluation = millis();
    sampler.attach_ms(1, sampleInputs);
    Serial.printf("BLOCKMELDER: Bremskontakt GPIO %u (Meldeadresse %u), Zielkontakt GPIO %u (Meldeadresse %u), Nachlaufzeit %u ms\r\n",
                  contactPins[0], paramValue(P_ADDRESS_BRAKE), contactPins[1], paramValue(P_ADDRESS_TARGET), paramValue(P_HOLD));
}

void BlockDecoder::loop()
{
    DecoderBase::loop();

    uint32_t now = millis();
    if (now - lastEvaluation >= SAMPLE_WINDOW_MS)
    {
        lastEvaluation = now;
        evaluate();
    }

    // Just registered with the bridge (after switching on, or after STOPP/GO, because the
    // supply comes from the track): report both contacts again. Reports sent before the
    // registration did not reach Win-Digipet.
    uint8_t id = aliveGetDecoderID();
    if (id != lastDecoderId)
    {
        lastDecoderId = id;
        if (id != INVALID_ASSIGNED_ID)
            for (uint8_t c = 0; c < CONTACTS; c++)
                report(c, occupied[c]);
    }
}

void BlockDecoder::evaluate()
{
    uint32_t now = millis();
    for (uint8_t c = 0; c < CONTACTS; c++)
    {
        noInterrupts();
        uint16_t lows = lowSamples[c];
        lowSamples[c] = 0;
        interrupts();

        bool current = lows >= MIN_LOW_SAMPLES;
        if (current)
            lastSeenOccupied[c] = now;

        if (current && !occupied[c])
        {
            occupied[c] = true; // occupied: report at once
            Serial.printf("BLOCKMELDER: %s belegt\r\n", CONTACT_NAMES[c]);
            report(c, true);
        }
        else if (!current && occupied[c] && now - lastSeenOccupied[c] >= paramValue(P_HOLD))
        {
            occupied[c] = false; // free: only after the hold time
            Serial.printf("BLOCKMELDER: %s frei\r\n", CONTACT_NAMES[c]);
            report(c, false);
        }
    }
}

// S88 event to the bridge, which passes it on to Win-Digipet and the GUI:
// D2/D3 contact number, D4 old state, D5 new state (as the feedback decoder does)
void BlockDecoder::report(uint8_t contact, bool isOccupied)
{
    if (aliveGetDecoderID() == INVALID_ASSIGNED_ID)
        return; // not registered yet: reported again after the registration
    uint8_t frame[CAN_FRAME_SIZE] = {0};
    frame[CANcmd] = S88_EVENT_R;
    frame[hash0] = hasharr[0];
    frame[hash1] = hasharr[1];
    frame[Framelng] = 8;
    frame[data3] = (uint8_t)paramValue(contact == 0 ? P_ADDRESS_BRAKE : P_ADDRESS_TARGET);
    frame[data4] = isOccupied ? 0 : 1;
    frame[data5] = isOccupied ? 1 : 0;
    sendCanFrame(frame);
}

// Win-Digipet asks for the state of a contact: S88_EVENT with DLC 4, D2/D3 contact number
void BlockDecoder::onCanFrame(const uint8_t *frame)
{
    if (frame[CANcmd] != S88_EVENT || frame[Framelng] != 4)
        return;
    for (uint8_t c = 0; c < CONTACTS; c++)
        if (paramValue(c == 0 ? P_ADDRESS_BRAKE : P_ADDRESS_TARGET) == frame[data3])
        {
            report(c, occupied[c]);
            break;
        }
}

// measured value: occupied contacts as a bit mask (contact 1 = bit 0)
uint8_t BlockDecoder::getAliveValues(uint16_t *values, uint8_t maxValues)
{
    if (maxValues < 1)
        return 0;
    values[0] = (occupied[0] ? 1 : 0) | (occupied[1] ? 2 : 0);
    return 1;
}

#endif
