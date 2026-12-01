using UnityEngine;
using System;
public class TimerManager : MonoBehaviour
{
    private float timer = 0;
    private bool TimerOn = false;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {

    }

    // Update is called once per frame
    void Update()
    {
        if (TimerOn)
        {
            timer += Time.deltaTime;
        }
    }

    public string GetTimerAsString() 
    { 
        TimeSpan t = TimeSpan.FromSeconds(timer);
        string formatted = $"{(int)t.TotalMinutes}m{t.Seconds:D2}s";
        return formatted;
    }
    public void ResetTimer() { timer = 0; }
    public void SetTimingEnabled(bool state) {TimerOn = state;}
}
