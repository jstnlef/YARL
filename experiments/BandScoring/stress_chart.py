"""Emit a synthetic scoring load fixture on stdout. No audio is required."""
print("""[Song]
{
  Resolution = 192
}
[SyncTrack]
{
  0 = TS 4
  0 = B 120000
}
[ExpertSingle]
{""")
for index in range(12500):
    tick = 384 + index * 48
    if index % 64 == 0:
        print(f"  {tick} = S 2 768")
    print(f"  {tick} = N {index % 5} 0")
print("}")
