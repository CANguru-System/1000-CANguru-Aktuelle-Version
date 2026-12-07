#include "protocol_constants_core.h"
#include "DecoderBase.h"
#include "DecoderFactory.h"

#if DECODER_TYPE == DEVTYPE_SIGNAL || DECODER_TYPE == DEVTYPE_SWITCH
#include "../features/accessory/StepperAccessory.h"
#elif DECODER_TYPE == DEVTYPE_LEDSIGNAL
#include "../features/accessory/LedSignalAccessory.h"
#elif DECODER_TYPE == DEVTYPE_POWER
#include "../features/power/PowerDecoder.h"
#elif DECODER_TYPE == DEVTYPE_RM
#include "../features/feedback/FeedbackDecoder.h"
#elif DECODER_TYPE == DEVTYPE_LIGHT
#include "../features/light/LightAccessory.h"
#elif DECODER_TYPE == DEVTYPE_BLOCK
#include "../features/feedback/BlockDecoder.h"
#endif

DecoderBase* createDecoder() {
#if DECODER_TYPE == DEVTYPE_SIGNAL || DECODER_TYPE == DEVTYPE_SWITCH
    // Weiche und Formsignal: Zubehör-Decoder mit Stepper-Antrieb (ein Quelltext)
    return new StepperAccessory();
#elif DECODER_TYPE == DEVTYPE_LEDSIGNAL
    // vier LED-Lichtsignale rot/grün (klassischer ESP32)
    return new LedSignalAccessory();
#elif DECODER_TYPE == DEVTYPE_POWER
    return new PowerDecoder();
#elif DECODER_TYPE == DEVTYPE_RM
    return new FeedbackDecoder();
#elif DECODER_TYPE == DEVTYPE_LIGHT
    // Gebäudebeleuchtung: WS2812-Streifen, ein- und ausschaltbar wie ein Zubehörteil
    return new LightAccessory();
#elif DECODER_TYPE == DEVTYPE_BLOCK
    // Blockmelder: Brems- und Zielkontakt eines Blocks (ESP32-C3, Versorgung aus dem Gleis)
    return new BlockDecoder();
#else
    return nullptr;
#endif
}
