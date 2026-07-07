using System;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;

public class CustomCombatMod : Script
{
    // ==================== НАСТРОЙКИ ====================

    // Прицел
    private const float CrosshairScale = 0.5f; // на 50% меньше стандартного

    // Отдача (в градусах за выстрел)
    private const float RecoilPitchMin = 0.9f;   // подброс вверх, мин.
    private const float RecoilPitchMax = 1.6f;   // подброс вверх, макс.
    private const float RecoilYawSpread = 0.35f; // случайный увод по горизонтали
    private const float RecoilRecoverySpeed = 6.0f; // скорость возврата камеры (град/сек)

    // Тряска камеры от первого лица
    private const float FpsShakeAmplitude = 1.8f; // сила усиленной тряски
    private const CameraShake FpsShakeType = CameraShake.Hand;

    // ==================== ВНУТРЕННЕЕ СОСТОЯНИЕ ====================

    private float currentRecoilPitch = 0f;
    private float currentRecoilYaw = 0f;
    private readonly Random rng = new Random();

    private int lastAmmoInClip = -1;
    private WeaponHash lastWeaponHash;

    private int lastShakeAmmo = -1;

    public CustomCombatMod()
    {
        Tick += OnTick;
        Aborted += OnAborted;
    }

    private void OnAborted(object sender, EventArgs e)
    {
        // Пока пусто — эффект убийства временно не трогаем.
    }

    private void OnTick(object sender, EventArgs e)
    {
        Ped player = Game.Player.Character;
        if (player == null || !player.Exists())
            return;

        HandleKillEffectSuppression();
        HandleRecoil(player);
        HandleFirstPersonShake(player);
        DrawCustomCrosshair(player);
    }

    // ==================== 1. ОТКЛЮЧЕНИЕ ЭКРАННОЙ ВСПЫШКИ / ЦВЕТОКОРРЕКЦИИ ПОСЛЕ УБИЙСТВА ====================

    private void HandleKillEffectSuppression()
    {
        // Временно отключено: нужные нейтивы (ANIMPOSTFX_STOP_ALL и т.п.) отсутствуют
        // в Hash enum этой сборки SHVDN. Вернёмся к этой функции отдельно.
    }

    // ==================== 2. КАСТОМНЫЙ ПРИЦЕЛ (-50%) ====================

    private void DrawCustomCrosshair(Ped player)
    {
        // Прицела больше нет вообще — просто прячем стандартный HUD-компонент каждый кадр
        // (HudComponent 14 = Reticle).
        Function.Call(Hash.HIDE_HUD_COMPONENT_THIS_FRAME, 14);
    }

    // ==================== 3. РЕАЛИСТИЧНАЯ ОТДАЧА С УВОДОМ КАМЕРЫ ВВЕРХ ====================

    private void HandleRecoil(Ped player)
    {
        if (!player.IsInCombat && !player.IsShooting)
        {
            RecoverRecoil();
            return;
        }

        Weapon currentWeapon = player.Weapons.Current;
        if (currentWeapon == null || currentWeapon.Hash == WeaponHash.Unarmed)
        {
            RecoverRecoil();
            return;
        }

        int ammoInClip = currentWeapon.AmmoInClip;

        bool weaponChanged = currentWeapon.Hash != lastWeaponHash;
        if (!weaponChanged && lastAmmoInClip >= 0 && ammoInClip < lastAmmoInClip)
        {
            ApplyRecoilKick();
        }

        lastAmmoInClip = ammoInClip;
        lastWeaponHash = currentWeapon.Hash;

        RecoverRecoil();
    }

    private void ApplyRecoilKick()
    {
        bool isAiming = Game.Player.IsAiming;

        if (!isAiming)
        {
            // Стрельба от бедра — отдача слабее
            currentRecoilPitch += (float)(rng.NextDouble() * (RecoilPitchMin - 0.3f) + 0.3f);
        }
        else
        {
            currentRecoilPitch += (float)(rng.NextDouble() * (RecoilPitchMax - RecoilPitchMin) + RecoilPitchMin);
        }

        currentRecoilYaw += (float)((rng.NextDouble() * 2.0 - 1.0) * RecoilYawSpread);

        currentRecoilPitch = Math.Min(currentRecoilPitch, 12.0f);
        currentRecoilYaw = Math.Max(-6.0f, Math.Min(6.0f, currentRecoilYaw));

        ApplyCameraOffset(currentRecoilPitch * 0.12f, currentRecoilYaw * 0.12f);
    }

    private void RecoverRecoil()
    {
        if (currentRecoilPitch <= 0.001f && Math.Abs(currentRecoilYaw) <= 0.001f)
        {
            currentRecoilPitch = 0f;
            currentRecoilYaw = 0f;
            return;
        }

        float dt = Game.LastFrameTime;
        float recoveryStep = RecoilRecoverySpeed * dt;

        float pitchBefore = currentRecoilPitch;
        float yawBefore = currentRecoilYaw;

        currentRecoilPitch = Math.Max(0f, currentRecoilPitch - recoveryStep);
        if (currentRecoilYaw > 0)
            currentRecoilYaw = Math.Max(0f, currentRecoilYaw - recoveryStep * 0.6f);
        else if (currentRecoilYaw < 0)
            currentRecoilYaw = Math.Min(0f, currentRecoilYaw + recoveryStep * 0.6f);

        float pitchDelta = currentRecoilPitch - pitchBefore;
        float yawDelta = currentRecoilYaw - yawBefore;

        if (Math.Abs(pitchDelta) > 0.0001f || Math.Abs(yawDelta) > 0.0001f)
            ApplyCameraOffset(pitchDelta * 0.12f, yawDelta * 0.12f);
    }

    private void ApplyCameraOffset(float pitchDelta, float yawDelta)
    {
        // Используем свойства GameplayCamera вместо нейтивов _SET_GAMEPLAY_CAM_RELATIVE_*,
        // которых нет в Hash enum этой сборки.
        GameplayCamera.RelativePitch += pitchDelta;
        GameplayCamera.RelativeHeading += yawDelta;
    }

    // ==================== 4. УСИЛЕННАЯ ТРЯСКА КАМЕРЫ ОТ ПЕРВОГО ЛИЦА ====================

    private void HandleFirstPersonShake(Ped player)
    {
        bool isFirstPerson = GameplayCamera.IsRendering &&
            Function.Call<int>(Hash.GET_FOLLOW_PED_CAM_VIEW_MODE) == 4; // 4 = First Person

        if (!isFirstPerson)
            return;

        bool justFired = CheckWeaponFiredForShake(player);

        if (justFired)
        {
            if (!GameplayCamera.IsShaking)
                GameplayCamera.Shake(FpsShakeType, FpsShakeAmplitude);
            else
                GameplayCamera.ShakeAmplitude = FpsShakeAmplitude;
        }
    }

    private bool CheckWeaponFiredForShake(Ped player)
    {
        Weapon currentWeapon = player.Weapons.Current;
        if (currentWeapon == null)
        {
            lastShakeAmmo = -1;
            return false;
        }

        int ammo = currentWeapon.AmmoInClip;
        bool fired = lastShakeAmmo >= 0 && ammo < lastShakeAmmo;
        lastShakeAmmo = ammo;
        return fired;
    }
}