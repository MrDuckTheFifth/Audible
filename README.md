# Audible

Background ambience for A Township Tale. Put your own .wav audio files in the generated "Audible" folder to have ambience tracks playing automatically while you are in-game.

## Adding sounds

Start the game once and Audible makes these folders next to `A Township Tale.exe`:

```
Audible\
  Town_Daytime_Ambience\
  Town_Nighttime_Ambience\
  
  Small_Area_Daytime_Ambience\
  Small_Area_Nighttime_Ambience\
  
  Wilds_Daytime_Ambience\
  Wilds_Nighttime_Ambience\
  
  Climbing_Tower_Ambience\
  
  Caves_Ambience\
```

- Files in `Daytime_Ambience` categories or `Nighttime_Ambience` categories play during that part of the day.
- Each folder comes with a `Away_From_Players` subfolder which can contain audio files that would only play if there are no other players within 100 m
- Every audio file will be shuffed. The mod will try not to replay the same ambience music twice unless it's required to.

> [!WARNING]
> Only .wav files are supported.

## Credits

Huge thanks to Shadow for helping me convert from my old Unity listener setup to ATT's Wwise system!