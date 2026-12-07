#pragma once

#include <Arduino.h>
#include "DecoderBase.h"

// Blockmelder: meldet Brems- und Zielkontakt eines Blocks an Win-Digipet.
//
// Hardware: ESP32-C3 (SuperMini/XIAO) auf einer eigenen Melderplatine, die sich ihre
// Versorgung aus dem Gleis holt (Gleichrichter, Schaltregler 5 V) und auf Wunsch auch
// das benachbarte Formsignal mit 5 V versorgt. Je Kontakt ein Melder-Kanal wie auf der
// Melderplatine des Rückmelders (Dioden + Optokoppler EL817), Ausgang mit 10 kOhm nach
// 3,3 V und 100 nF nach Masse: belegt = LOW.
//
//   Kontakt 1 = Bremskontakt an GPIO 4
//   Kontakt 2 = Zielkontakt  an GPIO 3
//
// Gemeldet wird wie beim Rückmelder (S88_EVENT_R); Win-Digipet sieht zwei gewöhnliche
// Kontakte. Weil die Versorgung bei STOPP wegfällt, startet der Blockmelder nach GO neu;
// sobald er wieder bei der Bridge angemeldet ist, meldet er seine Kontakte erneut.
class BlockDecoder : public DecoderBase
{
public:
    static const uint8_t CONTACTS = 2;

    BlockDecoder() = default;

    void setup() override;
    void loop() override;

    void onCanFrame(const uint8_t *frame) override;
    uint8_t getAliveValues(uint16_t *values, uint8_t maxValues) override;

    // Selbstbeschreibung: Meldeadressen, Nachlaufzeit; Messwert Belegung
    uint8_t paramCount() const override;
    const Cg2ParamDef *paramDef(uint8_t n) const override;
    CANguruPreferences *paramPrefs() override;
    uint8_t valueCount() const override;
    const Cg2InfoDef *valueDef(uint8_t n) const override;

private:
    void evaluate();
    void report(uint8_t contact, bool occupied);

    bool occupied[CONTACTS] = {false, false};
    uint32_t lastSeenOccupied[CONTACTS] = {0, 0};
    uint32_t lastEvaluation = 0;
    uint8_t lastDecoderId = 0;
};
