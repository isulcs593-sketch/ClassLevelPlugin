# ClassLevel — plugin TShock (net9.0)

Pilih kelas setelah login, dapat EXP dari membunuh monster, naik level 1–100, dan dapat bonus sesuai kelas.

## Build
1. Pasang .NET 9 SDK.
2. Taruh `ClassLevel.csproj` dan `ClassLevelPlugin.cs` di satu folder.
3. `dotnet build -c Release`
4. Salin **`ClassLevel.dll` dan `YamlDotNet.dll`** dari `bin/Release/net9.0/` ke folder `ServerPlugins`, lalu restart server.

## Permission
| Permission | Untuk | Fungsi |
|---|---|---|
| `classlevel.use` | Semua pemain | `/class`, `/exp` |
| `classlevel.admin` | Owner/admin | `/classadmin ...` |

Saat server start, plugin otomatis memberi `classlevel.use` ke grup `default` dan `classlevel.use` + `classlevel.admin` ke grup `owner` (bisa dimatikan lewat `AutoGrantPermissions`, nama grup bisa diganti lewat `PlayerGroup` / `OwnerGroup`).

Kalau mau manual (lewat konsol server atau in-game):
```
/group addperm default classlevel.use
/group addperm owner classlevel.admin
/user group <namaAkunKamu> owner
```
Akun **superadmin** otomatis punya semua permission.

## Perintah
| Perintah | Fungsi |
|---|---|
| `/class` atau `/kelas` | Lihat kelas, atau `/class melee|ranger|mage|summoner` untuk memilih (sekali saja) |
| `/exp` atau `/level` | Lihat level, EXP, dan bonus |
| `/classadmin reload` | Muat ulang `ClassLevel.json` tanpa restart |
| `/classadmin setlevel <pemain> <lvl>` | Atur level |
| `/classadmin reset <pemain>` | Reset kelas, level, EXP |
| `/classadmin setclass <pemain> <kelas>` | Paksa ganti kelas |

## Sistem EXP (di `tshock/ClassLevel.yml`)
**Kurva level:** `EXP = 40 + 15*(L-1) + 1.5*(L-1)²`. Level 1→2 = 40, level 20→21 ≈ 900, level 50→51 ≈ 4.400, level 99→100 ≈ 16.000. Total sampai level 100 ≈ 554 ribu EXP.

**Monster biasa:** `(nyawa × (1 + defense/20) × (1 + damage/150)) ^ 0.6 × 0.4`. Jadi semua mob otomatis menyesuaikan kekuatannya (termasuk mob Hardmode, event, Pillar):
| Monster | Perkiraan EXP |
|---|---|
| Blue Slime | ~3 |
| Zombie / Demon Eye | ~5 |
| Armored Skeleton | ~17 |
| Musuh Solar Pillar | ~90 |

**Boss, mini boss, event:** nilai tetap lewat `ExpOverrides`.
| Boss | EXP |
|---|---|
| King Slime | 250 |
| Eye of Cthulhu | 450 |
| Eater of Worlds | 650 (sekali, saat segmen terakhir mati) |
| Brain of Cthulhu | 650 |
| Queen Bee | 750 |
| Deerclops | 800 |
| Skeletron | 1.000 |
| Wall of Flesh | 2.800 |
| Queen Slime | 2.200 |
| Retinazer / Spazmatism | 1.800 masing-masing |
| The Destroyer | 3.600 |
| Skeletron Prime | 4.000 |
| Plantera | 7.000 |
| Golem | 9.000 |
| Duke Fishron | 9.000 |
| Lunatic Cultist | 8.000 |
| Empress of Light | 11.000 |
| Pillar (tiap pillar) | 4.000 |
| Moon Lord | 40.000 (+1.500 per kepala/tangan) |
| Mini boss (Mothron, Pumpking, Ice Queen, Betsy, Martian Saucer, dll.) | 500–6.000 |

Isi `ExpOverrides` berupa `"NamaNPC": exp`. Nama = nama konstanta `NPCID` (mis. `"KingSlime"`) atau angka ID (mis. `"50"`). Isi `0` supaya NPC tidak memberi EXP. Boss yang tidak ada di daftar memakai rumus × `UnlistedBossMultiplier` (4).

**Opsi lain:**
- `ExpMultiplier` — pengali global. Kecilkan (mis. `0.5`) agar lebih sulit.
- `SplitExpBetweenPlayers` — `true` membagi EXP rata ke pemain yang ikut memukul.
- `ExpPower`, `ExpScale` — kurva EXP monster biasa.
- `LevelBaseExp`, `LevelLinearExp`, `LevelQuadraticExp` — kurva level.
- Segmen cacing (selain kepala), target dummy, critter, NPC statue, dan NPC kota tidak memberi EXP.

## Bonus per level
- Damage: Melee/Ranger/Mage +0,5% per level, Summoner +0,6% per level.
- Crit: +0,25% peluang per level; Ranger +0,3% peluang tembakan cepat per level.
- Buff vanilla:
  - Melee: Ironskin (5), Endurance (25), Wrath (50), Rage (75)
  - Ranger: Archery (5), Swiftness (25), Ammo Reservation (50), Rage (75)
  - Mage: Mana Regeneration (5), Magic Power (25), Clairvoyance (50), Rage (75)
  - Summoner: Summoning (5, +1 minion), Bewitched (40, +1 minion), Wrath (60)

## File
- Config: `tshock/ClassLevel.yml` (dibuat otomatis saat pertama jalan; kalau ada `ClassLevel.json` lama, isinya diimpor). Opsi yang tidak ada di file memakai nilai bawaan. Muat ulang dengan `/classadmin reload`.
- Data pemain: `tshock/ClassLevelPlayers.json` (per nama akun)

## Batasan
- Bonus hanya aktif jika senjata yang dipegang cocok dengan kelas.
- Serangan minion dihitung dari senjata yang sedang dipegang.
- "Kecepatan serangan" ranger diaproksimasi lewat peluang serangan tambahan.
