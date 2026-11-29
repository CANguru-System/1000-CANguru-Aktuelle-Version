#include <Arduino.h>
#include "protocol_constants_core.h"
#include "Bridge_Decoder.h"
#include <esp_now.h>
#include <CAN_const.h>
#include "driver/gpio.h"
#include "driver/twai.h"
#include <CAN_proc.h>
#include <gui_proc.h>
#include "gui_link.h"
#include <alive.h>
#include <wdp_proc.h>
#include <globals.h>
#include <ETH.h>
#include <WiFiUdp.h>
#include "WiFiUdp.h"

ToGUICANFrameItem FiFoFromCAN[64];
volatile int FiFoFromCANHead = 0;
volatile int FiFoFromCANTail = 0;
uint32_t canSeq = 0;
ToCANItem FiFo2CAN[64];
volatile int ToCANHead = 0;
volatile int ToCANTail = 0;
uint8_t hasharr[2];
uint8_t uid_device[4];
bool GB_found;
bool MS2_found;

// Who is on the CAN bus: the bridge pings every 5 s itself (the GUI pings too, but pauses
// during OTA). A device whose answer is missing for 15 s counts as gone.
static const unsigned long BUS_PING_INTERVAL_MS = 5000;
static const unsigned long BUS_DEVICE_TIMEOUT_MS = 15000;
static unsigned long lastBusPing = 0;
static unsigned long lastGbSeen = 0;
static unsigned long lastMs2Seen = 0;

void sendCanFrame(uint8_t *data, bool hash);
void sendPowerState(uint8_t state);

void generateHash()
{
#define UID_BASE 0x45009195ULL // CAN-UID
  //  uint32_t uid = UID_BASE + (DEVTYPE - DEVTYPE_BASE - 1) * maxdevice + offset;
  uint32_t uid = UID_BASE; // UID_BASE + offset;
  uid_device[0] = (uint8_t)(uid >> 24);
  uid_device[1] = (uint8_t)(uid >> 16);
  uid_device[2] = (uint8_t)(uid >> 8);
  uid_device[3] = (uint8_t)uid;
  uint16_t highbyte = uid >> 16;
  uint16_t lowbyte = uid;
  uint16_t hash = highbyte ^ lowbyte;
  bitWrite(hash, 7, 0);
  bitWrite(hash, 8, 1);
  bitWrite(hash, 9, 1);
  hasharr[0] = hash >> 8;
  hasharr[1] = hash;
}

// Optimierte TWAI‑Initialisierung und Loop‑Leselogik
// Initialisierung
void initTWAI()
{
  twai_general_config_t g_config = TWAI_GENERAL_CONFIG_DEFAULT(GPIO_NUM_5, GPIO_NUM_35, TWAI_MODE_NORMAL);
  g_config.rx_queue_len = 64;
  g_config.tx_queue_len = 32;

  twai_timing_config_t t_config = TWAI_TIMING_CONFIG_250KBITS();
  twai_filter_config_t f_config = TWAI_FILTER_CONFIG_ACCEPT_ALL();

  if (twai_driver_install(&g_config, &t_config, &f_config) != ESP_OK)
  {
    Serial.println("TWAI install failed");
    return;
  }

  if (twai_start() != ESP_OK)
  {
    Serial.println("TWAI start failed");
    return;
  }
  generateHash();
}

// -------------------- CAN-FIFO ------------------------
// FiFoFromCAN → geht zur GUI
// Das ist die FIFO für eingehende CAN‑Frames, also:
// Bridge empfängt CAN‑Frames vom CAN‑Bus
// legt sie in FiFoFromCAN
// sendFiFoFromCANToGUI() schickt sie per UDP an die GUI
// GUI sortiert sie und zeigt sie an
// 👉 FiFoFromCAN = CAN‑Empfangsrichtung

// ----------------------------------------------------
// CAN-Funktionen
// ----------------------------------------------------

// FiFoFromCAN = CAN rein
// eingehend

void enqueueCanToFifo(const uint8_t *buf, char c)
{
  int next = (FiFoFromCANHead + 1) % 64;
  if (next == FiFoFromCANTail)
  {
    // FIFO voll → verwerfen oder überschreiben
    return;
  }
  FiFoFromCAN[FiFoFromCANHead].seq = canSeq++;
  memcpy(FiFoFromCAN[FiFoFromCANHead].data, buf, CAN_FRAME_SIZE);
  FiFoFromCAN[FiFoFromCANHead].source = c;
  FiFoFromCANHead = next;
}

bool dequeueCanFromFifo(ToGUICANFrameItem &item)
{
  if (FiFoFromCANHead == FiFoFromCANTail)
    return false;
  item = FiFoFromCAN[FiFoFromCANTail];
  FiFoFromCANTail = (FiFoFromCANTail + 1) % 64;
  return true;
}

void readCANMsg()
{
  uint8_t buffer[] = {0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00};
  twai_message_t msgReceived;
  char cntBuffer[125];

  while (twai_receive(&msgReceived, 0) == ESP_OK)
  {
    msgReceived.identifier &= CAN_EFF_MASK;
    msgReceived.identifier = htonl(msgReceived.identifier);
    memcpy(buffer, &msgReceived.identifier, 4);
    buffer[4] = msgReceived.data_length_code;
    memcpy(&buffer[5], msgReceived.data, msgReceived.data_length_code);
    // An die GUI (und von dort an WDP)
    enqueueCanToFifo(buffer, 'M');
    // Ping answers: device id in data6/data7 - track box 0x0010, Mobile Station 0x0030 ... 0x0033
    if (buffer[CANcmd] == PING_R && buffer[Framelng] == 8 && buffer[data6] == 0x00)
    {
      if (buffer[data7] == DEVTYPE_GB)
      {
        GB_found = true;
        lastGbSeen = millis();
      }
      else if (buffer[data7] >= DEVTYPE_MS2 && buffer[data7] <= DEVTYPE_MS2 + 3)
      {
        MS2_found = true;
        lastMs2Seen = millis();
      }
    }
    // Stellbefehle anderer Geräte am CAN-Bus (z. B. MS2 an der Gleisbox) auch an die
    // CANguru-Decoder; bisher erreichten nur Befehle aus WDP und GUI die Decoder.
    // Nur der Befehl selbst, nicht die Quittungen (SWITCH_ACC_R) und keine PINGs.
    if (buffer[CANcmd] == SWITCH_ACC)
    {
      sendFrame2allDecoders(buffer, CAN_FRAME_SIZE);
    }
    // STOPP/GO anderer Geräte (z. B. MS2): Gleisspannung an GUI und Decoder melden,
    // wie bei STOPP/GO aus WDP und GUI (processCANFrames2CAN)
    if (buffer[CANcmd] == Sys_CMD && buffer[Framelng] == 0x05 && buffer[data4] <= 1)
    {
      sendPowerState(buffer[data4]);
    }
  }
}

// FiFo2CAN = CAN raus
// ausgehend
// schreibt einen CAN-Frame in die ausgehende FIFO
void checkBusDevices()
{
  unsigned long now = millis();
  if (now - lastBusPing >= BUS_PING_INTERVAL_MS)
  {
    lastBusPing = now;
    // only on the CAN bus; the answers reach the GUI (and from there WDP) as usual
    uint8_t ping[CAN_FRAME_SIZE] = {0x00, PING, 0x00, 0x00, 0x00};
    enqueueCANFrame2CAN(ping, hashEnabled);
  }
  if (GB_found && now - lastGbSeen > BUS_DEVICE_TIMEOUT_MS)
    GB_found = false;
  if (MS2_found && now - lastMs2Seen > BUS_DEVICE_TIMEOUT_MS)
    MS2_found = false;
}

void enqueueCANFrame2CAN(const uint8_t *data, bool hash)
{
  //  if (data[CANcmd] == 0x0F)
  //  {
  //    sendToWDP(data);
  //    return;
  //  }
  int next = (ToCANHead + 1) % 64;
  if (next == ToCANTail)
  {
    // FIFO voll → verwerfen oder überschreiben
    Serial.println("ToCAN CAN FIFO FULL");
    return;
  }

  memcpy(FiFo2CAN[ToCANHead].data, data, CAN_FRAME_SIZE);
  FiFo2CAN[ToCANHead].hash = hash;
  ToCANHead = next;
}

bool dequeueCANFrame2CAN(ToCANItem &item)
{
  if (ToCANHead == ToCANTail)
    return false;

  item = FiFo2CAN[ToCANTail];
  ToCANTail = (ToCANTail + 1) % 64;
  return true;
}

void sendCanFrame(uint8_t *data, bool hash)
{
  twai_message_t Message2Send;
  //
  // CAN uses (network) big endian format
  // Maerklin TCP/UDP Format: always 13 (CAN_FRAME_SIZE) bytes
  //   byte 0 - 3  CAN ID
  //   byte 4      DLC
  //   byte 5 - 12 CAN data
  //

  if (hash)
  {
    data[hash0] = hasharr[0];
    data[hash1] = hasharr[1];
  }

  // Ein CAN-Frame hat höchstens 8 Datenbytes; ein größerer DLC (z. B. aus einem
  // fehlerhaften UDP-Paket) würde über Message2Send.data hinaus schreiben.
  if (data[4] > 8)
  {
    Serial.printf("CAN: invalid DLC %u, frame dropped\r\n", data[4]);
    return;
  }

  // 1. CAN senden

  memset(&Message2Send, 0, sizeof(Message2Send));
  Message2Send.rtr = CAN_MSG_FLAG_RTR_;
  Message2Send.ss = CAN_MSG_FLAG_SS_;
  Message2Send.extd = CAN_MSG_FLAG_EXTD_;
  memcpy(&Message2Send.identifier, data, 4);
  Message2Send.identifier = ntohl(Message2Send.identifier);
  // Anzahl Datenbytes
  Message2Send.data_length_code = data[4];
  // Datenbytes
  if (Message2Send.data_length_code > 0)
    memcpy(&Message2Send.data, &data[5], Message2Send.data_length_code);
  twai_transmit(&Message2Send, 0);
}

// ---------------------------------------------------------
// Gleisspannung an/aus (STOPP/GO am CAN-Bus) an GUI und alle Decoder
// CG2_F_SESSION / CG2_SESSION_TRACK_POWER [an 0/1]
// ---------------------------------------------------------

void sendPowerState(uint8_t state)
{
  uint8_t payload[1] = {state};
  cg2SendToGui(CG2_F_SESSION, CG2_SESSION_TRACK_POWER, CG2_ID_BRIDGE, payload, sizeof(payload));
  sendTrackPowerToDecoders(state);
}

void processCANFrames2CAN()
{
  ToCANItem item;

  while (dequeueCANFrame2CAN(item))
  {

    // CAN-Frame senden
    sendCanFrame(item.data, item.hash);
    /*  SysSTOPP = new byte[]    { 0x00, 0x00, high, low, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00};
        SysGO =    new byte[]    { 0x00, 0x00, high, low, 0x05, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00};
        magicStart0 = new byte[] { 0x00, 0x36, high, low, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, (byte)'G' };
        magicStart1 = new byte[] { 0x00, 0x36, high, low, 0x05, 0x00, 0x00, 0x00, 0x00, 0x11, 0x00, 0x00, 0x00, (byte)'G' };
    */
    // Stromanzeige auf der GUI aktualisieren
    if (item.data[Framelng] == 0x05 && item.data[CANcmd] == Sys_CMD)
    {
      sendPowerState(item.data[data4]);
    }
  }
}

// an die GUI senden
void sendFiFoFromCANToGUI()
{
  if (GUIipIsNotSet())
    return;

  ToGUICANFrameItem item;
  while (dequeueCanFromFifo(item))
  {
    // Protokoll Version 2: CG2_F_CAN / CG2_CAN_TO_GUI [Sortiernummer u32][Frame 13][Quelle]
    cg2SendCanFrameToGui(item.seq, item.data, item.source);
    // An die WDP
    sendToWDP(item.data);
    //    printf("GUI: %d--%02X-%02X-%02X\r\n", item.seq, item.data[1], item.data[2], item.data[3]);
  }
}
