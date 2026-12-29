using BoneLib;
using Il2CppSLZ.Marrow;
using Il2CppSLZ.Marrow.Warehouse;
using MelonLoader;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Timeline.Serialization;
using Timeline.Serialization.Binary;
using Timeline.WorldRecording.Events.BuiltIn;
using Timeline.WorldRecording.StateCapturers;
using UnityEngine;
using UnityEngine.ProBuilder;

namespace Timeline.WorldRecording.Recorders
{
    // TODO: This can *probably* be moved to a ComponentManager<Gun> rather than its entirely own recorder.
    // It would just take some finangling to the ComponentManager handling, but it could work.
    public class GunRecorder : MarrowEntityRecorder
    {
        // For other mods: a recorded gun fired during playback.
        public static System.Action<GunRecorder> OnPlaybackGunFired;

        public Gun playbackGun;
        public Gun recordingGun;
        public int previousGunInstanceId = -1;

        private FloatCapturer pullbackPercCapture = new FloatCapturer();
        private float lastSlide = float.NaN;
        private int slideUpdates = 0;

        // Key: Gun InstanceID!
        private static Dictionary<int, GunRecorder> recorderCache = new Dictionary<int, GunRecorder>();

        public override byte SerializeableID => (byte) TimelineSerializedTypes.GUN_RECORDER;

        // The game has two flashes per gun and uses them again for every shot, so fast that a recording only ever saw the first.
        // The shots themselves are all recorded, so the flash comes with those, and the recorded flashes are left out.
        private const int flashesPerGun = 2;
        private static readonly HashSet<string> flashBarcodes = new HashSet<string>();
        private static readonly HashSet<string> knownGuns = new HashSet<string>();
        private readonly List<GameObject> flashes = new List<GameObject>();
        private int nextFlash = 0;
        private static bool flashFailed = false;

        public static bool IsFlash(string barcode) {
            return flashBarcodes.Contains(barcode);
        }

        // Looks up which flashes belong to the guns in the scene, before anything appears.
        public static void LearnFlashes(List<ObjectRecorder> recorders) {
            foreach (var recorder in recorders) {
                if (!(recorder is GunRecorder gun) || knownGuns.Contains(gun.EntityBarcode)) {
                    continue;
                }
                if (!gun.HasEvent(x => x is GunEvent fired && fired.eventType == GunEventTypes.FIRE)) {
                    continue;
                }

                try {
                    Barcode barcodeObj = new Barcode(gun.EntityBarcode);
                    if (!AssetWarehouse.Instance._crateRegistry.ContainsKey(barcodeObj)) {
                        continue;
                    }
                    knownGuns.Add(gun.EntityBarcode);

                    AssetWarehouse.Instance._crateRegistry[barcodeObj].TryCast<SpawnableCrate>().LoadAsset(new System.Action<GameObject>(o => {
                        Gun found = o ? o.GetComponentInChildren<Gun>(true) : null;
                        string flash = FlashBarcode(found);
                        if (flash == null || !found.firePointTransform || !flashBarcodes.Add(flash) || WorldPlayer.Instance == null) {
                            return;
                        }

                        // It took a while to load, and some are there already.
                        foreach (var other in WorldPlayer.Instance.playbackRecorders) {
                            if (other is MarrowEntityRecorder entity && entity.initialized && entity.EntityBarcode == flash) {
                                entity.OnPlaybackCompleted();
                                entity.targetObject = null;
                            }
                        }
                    }));
                }
                catch (Exception ex) {
                    Timeline.Logging.TimelineLogger.Msg("Looking for the flash of a gun: " + ex.Message);
                }
            }
        }

        private static string FlashBarcode(Gun gun) {
            if (!gun) {
                return null;
            }
            string id = gun.muzzleFlareSpawnable?.crateRef?.Barcode?.ID;
            if (string.IsNullOrEmpty(id) || !AssetWarehouse.Instance._crateRegistry.ContainsKey(new Barcode(id))) {
                return null;
            }
            return id;
        }

        private void MakeFlashes() {
            RemoveFlashes();

            string flash = FlashBarcode(playbackGun);
            if (flash == null || !IsFlash(flash)) {
                return;
            }

            AssetWarehouse.Instance._crateRegistry[new Barcode(flash)].TryCast<SpawnableCrate>().LoadAsset(new System.Action<GameObject>(o => {
                // The scene can have stopped while it was loading.
                if (!o || !playbackGun || flashes.Count > 0) {
                    return;
                }

                for (int i = 0; i < flashesPerGun; i++) {
                    GameObject go = GameObject.Instantiate(o);
                    go.SetActive(false);

                    var poolee = go.GetComponentInChildren<Il2CppSLZ.Marrow.Pool.Poolee>(true);
                    if (poolee) {
                        poolee.SpawnableCrate = null;
                    }
                    foreach (var body in go.GetComponentsInChildren<Rigidbody>(true)) {
                        body.isKinematic = true;
                    }
                    flashes.Add(go);
                }
            }));
        }

        private void ShowFlash() {
            if (flashes.Count == 0 || hidden || flashFailed) {
                return;
            }

            try {
                Transform muzzle = playbackGun.firePointTransform;
                GameObject flash = flashes[nextFlash % flashes.Count];
                nextFlash++;

                // Some flashes remove themselves.
                if (!flash) {
                    MakeFlashes();
                    return;
                }
                if (!muzzle) {
                    return;
                }

                // Switching it on is what makes it play.
                flash.SetActive(false);
                flash.transform.SetPositionAndRotation(muzzle.position, muzzle.rotation);
                flash.SetActive(true);
            }
            catch (Exception ex) {
                flashFailed = true;
                Timeline.Logging.TimelineLogger.Error("Muzzle flash: " + ex);
            }
        }

        private void RemoveFlashes() {
            foreach (var flash in flashes) {
                if (flash) {
                    GameObject.Destroy(flash);
                }
            }
            flashes.Clear();
        }

        public override void OnPlaybackCompleted() {
            RemoveFlashes();
            base.OnPlaybackCompleted();
        }

        public static bool TryGetRecorderFromCache(Gun gun, out GunRecorder recorder) {
            if (recorderCache.ContainsKey(gun.GetInstanceID()))
            {
                recorder = recorderCache[gun.GetInstanceID()];
                return true;
            }

            recorder = null;
            return false;
        }

        public override void UpdateEntityCache()
        {
            base.UpdateEntityCache();

            recorderCache.Remove(previousGunInstanceId);

            Gun gun = playbackEntity.GetComponentInChildren<Gun>();

            if (recorderCache.ContainsKey(gun.GetInstanceID()))
            {
                return;
            }

            recorderCache.Add(gun.GetInstanceID(), this);
            previousGunInstanceId = gun.GetInstanceID();
        }

        public override void Capture(float sceneTime)
        {
            base.Capture(sceneTime);
        }

        public override void Playback(float sceneTime)
        {
            base.Playback(sceneTime);

            // The slide only has to be told when it moves, and a little after that.
            float slide = pullbackPercCapture.GetValue(sceneTime);
            if (slide != lastSlide) {
                lastSlide = slide;
                slideUpdates = 10;
            }
            if (slideUpdates > 0) {
                slideUpdates--;
                UpdateSlidePercentage(slide);
            }
        }

        public void CaptureSlidePullPerc(float sceneTime, float perc) {
            pullbackPercCapture.Capture(sceneTime, perc);
        }

        public override void OnPlaybackSpawned(GameObject go) {
            base.OnPlaybackSpawned(go);
            playbackGun = go.GetComponentInChildren<Gun>();
            lastSlide = float.NaN;

            try {
                MakeFlashes();
            }
            catch (Exception ex) {
                Timeline.Logging.TimelineLogger.Error("Muzzle flash: " + ex);
            }
        }

        public override void OnRecordingEntitySet(GameObject go) {
            base.OnRecordingEntitySet(go);
            recordingGun = go.GetComponentInChildren<Gun>();
            AddActionsToGun();
        }

        public void AddActionsToGun() {
            if (!recordingGun) {
                return;
            }
            recordingGun.onFireDelegate += new System.Action<Gun>((g) => {
                if (recording)
                {
                    AddEvent(WorldPlayer.playHead, new GunEvent(GunEventTypes.FIRE));
                }
            });

            if (!recordingGun.slideVirtualController) {
                return;
            }

            recordingGun.slideVirtualController.OnSlideUpdate += new System.Action<float>((f) => {
                if (recording) {
                    CaptureSlidePullPerc(WorldPlayer.playHead, f);
                }
            });

            recordingGun.slideVirtualController.OnSlidePulled += new System.Action(() => {
                if (recording)
                {
                    AddEvent(WorldPlayer.playHead, new GunEvent(GunEventTypes.SLIDE_PULL));
                }
            });

            recordingGun.slideVirtualController.OnSlideReleased += new System.Action(() => {
                if (recording)
                {
                    AddEvent(WorldPlayer.playHead, new GunEvent(GunEventTypes.SLIDE_RELEASE));
                }
            });

            recordingGun.slideVirtualController.OnSlideGrabbed += new System.Action(() => {
                if (recording)
                {
                    AddEvent(WorldPlayer.playHead, new GunEvent(GunEventTypes.SLIDE_GRAB));
                }
            });

            recordingGun.slideVirtualController.OnSlideReturned += new System.Action(() => {
                if (recording)
                {
                    AddEvent(WorldPlayer.playHead, new GunEvent(GunEventTypes.SLIDE_RETURN));
                }
            });
        }

        public override void OnOverrideStart(float sceneTime)
        {
            base.OnOverrideStart(sceneTime);
            pullbackPercCapture.ClearAllDataAfterTime(sceneTime);
        }

        public void PlayGunSFX() {
            // Some guns do not use gunsfx to play their gunshots. Weird. Whatever.
            // Think about it later.
            // First, because a gun without sounds stops here.
            ShowFlash();
            playbackGun.gunSFX.GunShot();
            OnPlaybackGunFired?.Invoke(this);
        }

        public void TriggerGunSFX(GunEventTypes sfxEvent) {
            switch (sfxEvent) {
                case GunEventTypes.MAG_INSERT_SFX:
                    playbackGun.gunSFX.MagazineInsert();
                    break;
                case GunEventTypes.MAG_DROP_SFX:
                    playbackGun.gunSFX.MagazineDrop();
                    break;
            }
        }

        public void UpdateSlidePercentage(float perc)
        {
            if (!playbackGun) {
                return;
            }
            if (!playbackGun.slideVirtualController)
            {
                return;
            }
            playbackGun.slideVirtualController.OnSlideUpdate?.Invoke(perc);
        }

        public void SlidePull() {
            if (!playbackGun.slideVirtualController) {
                return;
            }
            slideUpdates = 10;
            playbackGun.slideVirtualController.OnSlidePulled.Invoke();
        }

        public void SlideGrab()
        {
            if (!playbackGun.slideVirtualController)
            {
                return;
            }
            slideUpdates = 10;
            playbackGun.slideVirtualController.OnSlideGrabbed.Invoke();
        }

        public void SlideGrabRelease()
        {
            if (!playbackGun.slideVirtualController)
            {
                return;
            }
            slideUpdates = 10;
            playbackGun.slideVirtualController.OnSlideReleased.Invoke();
        }

        public void SlideReturn()
        {
            if (!playbackGun.slideVirtualController)
            {
                return;
            }
            slideUpdates = 10;
            playbackGun.slideVirtualController.OnSlideReturned.Invoke();
        }

        public override int GetSize()
        {
            return base.GetSize() + pullbackPercCapture.GetSize();
        }

        public override void WriteToStream(BinaryStream stream)
        {
            base.WriteToStream(stream);

            stream.WriteSerializableMember(pullbackPercCapture);
        }

        public override void ReadFromStream(BinaryStream stream)
        {
            base.ReadFromStream(stream);

            pullbackPercCapture = (FloatCapturer) stream.ReadSerializableMember<FloatCapturer>();
        }
    }
}
